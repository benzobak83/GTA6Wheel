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

PROFILE = Path(os.environ["LOCALAPPDATA"]) / "GTA6Wheel" / "look-pose-v1.json"


def use_russian():
    choice = os.environ.get("GTA6WHEEL_LANGUAGE")
    if choice not in ("ru", "en"):
        try:
            choice = PROFILE.with_name("ui-language.txt").read_text(encoding="utf-8").strip()
        except (OSError, UnicodeError):
            choice = None
    if choice in ("ru", "en"):
        return choice == "ru"
    # Windows LANGID stores the primary language in its low 10 bits (Russian is 0x19).
    return sys.platform == "win32" and (ctypes.windll.kernel32.GetUserDefaultUILanguage() & 0x3ff) == 0x19


RUSSIAN = use_russian()


def tr(english, russian):
    return russian if RUSSIAN else english


TARGETS = np.array([(x, y) for y in (-1, 0, 1) for x in (-1, 0, 1)])
# All physical angles and UI limits use degrees.
OPTIONS = {
    key: (spec["initial"], spec["min"], spec["max"], tr(spec["labelEn"], spec["label"]))
    for key, spec in json.loads(Path(__file__).with_name("options.json").read_text(encoding="utf-8")).items()
}


def profile():
    defaults = {k: v[0] for k, v in OPTIONS.items()}
    path = PROFILE if PROFILE.exists() else PROFILE.with_name("look-v1.json")
    if not path.exists():
        return defaults, None
    data = json.loads(path.read_text(encoding="utf-8"))
    # Reuse the iris calibration only. Old pulse/speed and face offsets
    # are not angles and the original profile belongs to the old launcher.
    settings = defaults if path != PROFILE else {
        k: int(np.clip(data[k], low, high)) for k, (_, low, high, _) in OPTIONS.items()
    }
    points = np.array(data["points"], dtype=float)
    if points.shape != (9, 4) or not np.isfinite(points).all():
        raise ValueError(tr("Repeat calibration.", "Повторите калибровку."))
    return settings, points


def features(face, width, height):
    # MediaPipe face-mesh z has the same scale as normalized x. The camera
    # sees the driver's right side on image left. Positive yaw = user right,
    # positive pitch = down. Use rigid face landmarks even with closed eyes.
    def pt(i):
        p = face.landmark[i]
        return np.array([p.x * width, p.y * height, p.z * width])

    across = pt(263) - pt(33) + pt(356) - pt(127)
    down = pt(152) - pt(10)
    normal = np.cross(across, down)
    if np.linalg.norm(across) < 105 or normal[2] <= 0 or not np.isfinite(normal).all():
        return None
    yaw = math.degrees(math.atan2(normal[0], normal[2]))
    pitch = math.degrees(math.atan2(-normal[1], math.hypot(normal[0], normal[2])))
    eyes = []
    for a, b, top, bottom, iris in ((33, 133, 159, 145, 468), (362, 263, 386, 374, 473)):
        axis = (pt(b) - pt(a))[:2]
        size = axis @ axis
        vertical = np.array([-axis[1], axis[0]])
        if size < 12**2 or (pt(bottom) - pt(top))[:2] @ vertical < .13 * size:
            return np.array([np.nan, np.nan, yaw, pitch])
        delta = (pt(iris) - (pt(a) + pt(b)) / 2)[:2]
        eyes.append(np.array([delta @ axis, delta @ vertical]) / size)
    return np.r_[np.mean(eyes, axis=0), yaw, pitch]


class Controller:
    """Absolute target in hundredths of a degree. None releases the camera."""
    def __init__(self, settings, points):
        self.settings = settings
        self.center = points[4].copy()
        eye = points[:, :2] - self.center[:2]
        slope = (eye * TARGETS).sum(axis=0) / 6
        residual = np.sqrt(np.mean((eye - TARGETS * slope)**2, axis=0))
        self.usable = (abs(slope) >= [.012, .006]) & (residual < abs(slope) * .85)
        self.scale = np.divide(1., slope, out=np.zeros(2), where=self.usable)
        self.reset()

    def reset(self):
        self.filtered = np.zeros(2)
        self.last = None
        self.neutral = []
        self.ready = False

    def update(self, sample, now):
        if sample is None or not np.isfinite(sample[2:]).all():
            self.last = None
            self.neutral.clear()
            return None
        if not self.ready:
            # One quiet, forward-facing interval at startup or after PS.
            # Do not silently recalibrate on blinks or face reacquisition.
            if self.neutral and (now - self.neutral[-1][0] > .17 or
                    max(abs(sample[2:] - self.neutral[0][1][2:])) > 3):
                self.neutral.clear()
            self.neutral.append((now, sample.copy()))
            if len(self.neutral) < 6 or now - self.neutral[0][0] < .30:
                return None
            frames = np.array([x for _, x in self.neutral])
            self.center[2:] = np.median(frames[:, 2:], axis=0)
            valid = frames[np.isfinite(frames[:, :2]).all(axis=1)]
            if len(valid) >= 3:
                self.center[:2] = np.median(valid[:, :2], axis=0)
            self.neutral.clear()
            self.ready = True
        dt = .033 if self.last is None else min(.10, max(0., now - self.last))
        self.last = now
        s = self.settings
        delta = sample - self.center
        # The dead zone belongs to physical head movement. It must not
        # swallow an intentional glance made with the eyes alone.
        head = np.sign(delta[2:]) * np.maximum(0., abs(delta[2:]) - s["dead"])
        turn = head * (s["head"] / 100)
        iris = np.clip(np.nan_to_num(delta[:2]) * self.scale, -1., 1.)
        gaze = np.sign(iris) * np.maximum(0., abs(iris) - [.35, .55]) / [.65, .45]
        # At a mirror the eyes counter-rotate toward the monitor. Fade the
        # iris contribution so it cannot cancel a deliberate head turn.
        fade = max(0., 1. - np.linalg.norm(head) / 15.) if s["head"] else 1.
        target = turn + gaze * s["eyes"] * fade * [1., .45]
        limits = np.array([s["yaw"], s["pitch"]])
        target = np.clip(target, -limits, limits)
        self.filtered += (target - self.filtered) * (1 - math.exp(-1000 * dt / s["smooth"]))
        self.filtered = np.clip(self.filtered, -limits, limits)
        self.filtered[(target == 0) & (abs(self.filtered) < .15)] = 0
        return tuple(np.rint(self.filtered * 100).astype(int))


class Camera:
    def __init__(self):
        devices = [d for d in enumerate_cameras(cv2.CAP_DSHOW)
                   if d.name.strip().upper() == "GENERAL WEBCAM" and (d.vid, d.pid) == (0x1b3f, 0x2247)]
        if len(devices) != 1:
            raise RuntimeError(tr("Connect one GENERAL WEBCAM (1B3F:2247).", "Подключите одну GENERAL WEBCAM (1B3F:2247)."))
        self.cap = cv2.VideoCapture(devices[0].index, cv2.CAP_DSHOW)
        if not self.cap.isOpened():
            raise RuntimeError(tr("The camera is busy or unavailable. Check camera access in Windows.",
                                  "Камера занята или недоступна. Проверьте доступ в Windows."))
        self.cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
        self.cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)
        self.mesh = mp.solutions.face_mesh.FaceMesh(max_num_faces=1, refine_landmarks=True,
                                                   min_detection_confidence=.6, min_tracking_confidence=.6)

    def read(self):
        ok, image = self.cap.read()
        stamp = ctypes.c_longlong()
        ctypes.windll.kernel32.QueryPerformanceCounter(ctypes.byref(stamp))
        if not ok:
            raise RuntimeError(tr("Could not read a frame from GENERAL WEBCAM.", "Не удалось получить кадр GENERAL WEBCAM."))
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
        if center.is_set():
            center.clear()
            control.reset()
        pose = control.update(sample, time.monotonic())
        if pose is None:
            print("lost" if sample is None else "centering", flush=True)
        else:
            print(f"pose {stamp} {pose[0]} {pose[1]}", flush=True)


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
        raise RuntimeError(tr("Calibrate gaze tracking first.", "Сначала выполните настройку взгляда."))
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
