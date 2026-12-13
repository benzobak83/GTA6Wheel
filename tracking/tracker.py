"""GENERAL WEBCAM -> calibrated hybrid gaze and head input. No frame storage."""
import ctypes
import json
import math
import os
from pathlib import Path
import sys
import threading
import time

import cv2
from cv2_enumerate_cameras import enumerate_cameras
import mediapipe as mp
import numpy as np

PROFILE = Path(os.environ["LOCALAPPDATA"]) / "GTA6Wheel" / "look-v1.json"
TARGETS = np.array([(x, y) for y in (-1, 0, 1) for x in (-1, 0, 1)])
# Default, low, high, label. Stick speed and duration limit continuous spinning.
OPTIONS = {
    key: (spec["initial"], spec["min"], spec["max"], spec["label"])
    for key, spec in json.loads(Path(__file__).with_name("options.json").read_text(encoding="utf-8")).items()
}


def profile():
    defaults = {k: v[0] for k, v in OPTIONS.items()}
    if not PROFILE.exists():
        return defaults, None
    data = json.loads(PROFILE.read_text(encoding="utf-8"))
    settings = {k: int(np.clip(data[k], low, high)) for k, (_, low, high, _) in OPTIONS.items()}
    points = np.array(data["points"], dtype=float)
    if points.shape != (9, 4) or not np.isfinite(points).all():
        raise ValueError("Повторите калибровку.")
    return settings, points


def features(face, width, height):
    # Project both irises into the local eye coordinate system, removing
    # roll and scale. The raw DirectShow image is not mirrored.
    def pt(i):
        p = face.landmark[i]
        return np.array([p.x * width, p.y * height])

    eyes = []
    for a, b, top, bottom, iris in ((33, 133, 159, 145, 468), (362, 263, 386, 374, 473)):
        axis = pt(b) - pt(a)
        size = axis @ axis
        normal = np.array([-axis[1], axis[0]])
        if size < 12**2 or (pt(bottom) - pt(top)) @ normal < .13 * size:
            return None
        delta = pt(iris) - (pt(a) + pt(b)) / 2
        eyes.append(np.array([delta @ axis, delta @ normal]) / size)
    span = pt(263) - pt(33)
    nose = pt(1) - (pt(33) + pt(263)) / 2
    if span @ span < 55**2:
        return None
    head = np.array([-nose @ span, nose @ [-span[1], span[0]]]) / (span @ span)
    result = np.r_[np.mean(eyes, axis=0), head]
    return result if np.isfinite(result).all() else None


class Controller:
    def __init__(self, settings, points):
        self.settings = settings
        self.center = points[4].copy()
        # Separate slopes avoid a noisy vertical axis corrupting yaw.
        eye = points[:, :2] - self.center[:2]
        slope = (eye * TARGETS).sum(axis=0) / 6
        residual = np.sqrt(np.mean((eye - TARGETS * slope)**2, axis=0))
        self.usable = (abs(slope) >= [.012, .006]) & (residual < abs(slope) * .85)
        self.scale = np.divide(1., slope, out=np.zeros(2), where=self.usable)
        self.reset()

    def reset(self):
        self.filtered = np.zeros(2)
        self.last = None
        self.started = [None, None]
        self.armed = [False, False]

    def update(self, sample, now):
        if sample is None:
            self.reset()
            return 0, 0
        if self.last is not None and now - self.last > .17:
            self.reset()
        dt = .033 if self.last is None else now - self.last
        self.last = now
        s = self.settings
        delta = sample - self.center
        eye = np.clip(delta[:2] * self.scale, -1.2, 1.2)
        head = np.clip(delta[2:] / [.16, .12], -1.5, 1.5)
        # Looking back at the monitor while turning one's head produces an
        # opposing iris displacement. Keep deliberate head turns effective.
        gaze = s["eyes"] * eye / 100
        turn = s["head"] * head / 100
        opposition = (gaze * turn < 0) & (abs(turn) > .35)
        target = turn + np.where(opposition, gaze * .25, gaze)
        self.filtered += (target - self.filtered) * (1 - math.exp(-1000 * dt / s["smooth"]))
        dead = s["dead"] / 100
        # A persistent pitch offset must never consume the yaw pulse or
        # prevent it from rearming. Require neutral independently per axis.
        excess = np.zeros(2)
        for i in range(2):
            if not self.armed[i]:
                if abs(target[i]) < dead:
                    self.armed[i] = True
                    self.filtered[i] = target[i]
                continue
            # Release promptly at neutral, without a residual turn from
            # the smoothing filter. Do not send the old sign on reversal.
            if abs(target[i]) < dead * .6 or target[i] * self.filtered[i] < 0:
                self.filtered[i] = 0
                self.started[i] = None
                continue
            amount = abs(self.filtered[i]) - dead
            if amount <= 0:
                self.started[i] = None
                continue
            if self.started[i] is None:
                self.started[i] = now
            if (now - self.started[i]) * 1000 >= s["pulse"]:
                self.armed[i] = False
                self.started[i] = None
                continue
            excess[i] = amount / (1 - dead)
        length = np.linalg.norm(excess)
        if not length:
            return 0, 0
        # Reach the selected stick speed near the calibrated screen edge.
        # Suppress small cross-axis errors instead of steering diagonally.
        direction = np.sign(self.filtered) * excess**2
        limit = s["speed"] / 100
        floor = min(.40, limit * .85)
        speed = floor + (limit - floor) * min(1., length / .35)
        axes = direction * (32767 * speed / np.linalg.norm(direction))
        return tuple(np.rint(axes).astype(int))


class Camera:
    def __init__(self):
        devices = [d for d in enumerate_cameras(cv2.CAP_DSHOW)
                   if d.name.strip().upper() == "GENERAL WEBCAM" and (d.vid, d.pid) == (0x1b3f, 0x2247)]
        if len(devices) != 1:
            raise RuntimeError("Подключите одну GENERAL WEBCAM (1B3F:2247).")
        self.cap = cv2.VideoCapture(devices[0].index, cv2.CAP_DSHOW)
        if not self.cap.isOpened():
            raise RuntimeError("Камера занята или недоступна. Проверьте доступ в Windows.")
        self.cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
        self.cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)
        self.mesh = mp.solutions.face_mesh.FaceMesh(max_num_faces=1, refine_landmarks=True,
                                                   min_detection_confidence=.6, min_tracking_confidence=.6)

    def read(self):
        ok, image = self.cap.read()
        stamp = ctypes.c_longlong()
        ctypes.windll.kernel32.QueryPerformanceCounter(ctypes.byref(stamp))
        if not ok:
            raise RuntimeError("Не удалось получить кадр GENERAL WEBCAM.")
        rgb = cv2.cvtColor(image, cv2.COLOR_BGR2RGB)
        faces = self.mesh.process(rgb).multi_face_landmarks
        data = features(faces[0], image.shape[1], image.shape[0]) if faces else None
        return stamp.value, rgb, data

    def close(self):
        self.cap.release()
        self.mesh.close()


def stream(camera, control):
    stop = threading.Event()
    center = threading.Event()

    def commands():
        for line in sys.stdin:
            if line.strip() == "center":
                center.set()
        stop.set()

    threading.Thread(target=commands, daemon=True).start()
    while not stop.is_set():
        stamp, _, sample = camera.read()
        if center.is_set() and sample is not None:
            center.clear()
            control.center = sample.copy()
            control.reset()
        x, y = control.update(sample, time.monotonic())
        print(f"{stamp} {x} {y}" if sample is not None else "lost", flush=True)


def main():
    cv2.setNumThreads(1)
    if "--setup" in sys.argv:
        from setup_ui import setup
        setup()
        return
    if "--probe" in sys.argv:
        camera = Camera()
        try:
            for _ in range(10):
                stamp, frame, _ = camera.read()
            print("GENERAL WEBCAM", frame.shape, stamp)
        finally:
            camera.close()
        return
    settings, points = profile()
    if points is None:
        raise RuntimeError("Сначала выполните настройку взгляда.")
    camera = Camera()
    try:
        stream(camera, Controller(settings, points))
    finally:
        camera.close()


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        print("error", str(error).splitlines()[0], flush=True)
        sys.exit(1)
