"""Webcam -> head orientation. No frame storage."""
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
def localization():
    language = os.environ.get("GTA6WHEEL_LANGUAGE")
    if language is None:
        try:
            language = PROFILE.with_name("language.txt").read_text(encoding="utf-8").strip()
        except OSError:
            try:
                language = PROFILE.with_name("ui-language.txt").read_text(encoding="utf-8").strip()
            except OSError:
                language = None
    if language not in ("ru", "en"):
        russian = sys.platform == "win32" and (ctypes.windll.kernel32.GetUserDefaultUILanguage() & 1023) == 25
        language = "ru" if russian else "en"
    if language == "en":
        return json.loads(Path(__file__).with_name("english.json").read_text(encoding="utf-8"))
    return {}


TRANSLATIONS = localization()


def localize(text):
    return TRANSLATIONS.get(text, text)


# All physical angles and UI limits use degrees.
OPTIONS = {
    key: (spec["initial"], spec["min"], spec["max"], localize(spec["label"]))
    for key, spec in json.loads(Path(__file__).with_name("options.json").read_text(encoding="utf-8")).items()
}


def profile():
    data = json.loads(PROFILE.read_text(encoding="utf-8")) if PROFILE.exists() else {}
    return {k: int(np.clip(data.get(k, default), low, high))
            for k, (default, low, high, _) in OPTIONS.items()}


def calibrated_span(samples):
    # Each row of the screen has a left, centre and right measurement.
    points = np.asarray(samples, dtype=float)
    if points.shape != (9,) or not np.isfinite(points).all():
        return None
    grid = points.reshape(3, 3)
    left, middle, right = np.median(grid, axis=0)
    if (.025 < middle - right < .13 and .025 < left - middle < .13
            and np.all(grid[:, 0] > grid[:, 2])):
        return (left - right) / 2
    return None


def eye_range():
    # Legacy nine-point samples store horizontal iris displacement in eye widths.
    # Use only the span. Neutral is captured again at startup and on PS.
    for path in (PROFILE, PROFILE.with_name("look-pose-v1.before-head-only.json"),
                 PROFILE.with_name("look-v1.json")):
        try:
            data = json.loads(path.read_text(encoding="utf-8"))
            if "eyePoints" in data:
                span = calibrated_span(data["eyePoints"])
                if span is not None:
                    return span
            points = np.asarray(data["points"], dtype=float)
            if points.shape == (9, 4):
                span = calibrated_span(points[:, 0])
                if span is not None:
                    return span
        except (OSError, KeyError, ValueError, TypeError):
            continue
    return .055


def iris_offset(pt):
    offsets = []
    for a, b, top, bottom, iris in ((33, 133, 159, 145, 468), (362, 263, 386, 374, 473)):
        axis = (pt(b) - pt(a))[:2]
        size = axis @ axis
        lid = (pt(bottom) - pt(top))[:2]
        if size < 12**2 or lid @ np.array([-axis[1], axis[0]]) < .14 * size:
            return np.nan, np.nan
        offset = (pt(iris) - (pt(a) + pt(b)) / 2)[:2] @ axis / size
        if abs(offset) > .25:
            return np.nan, np.nan
        vertical = (pt(iris) - (pt(a) + pt(b)) / 2)[:2] @ np.array([-axis[1], axis[0]]) / size
        offsets.append((offset, vertical))
    # Each eye has its own resting offset. Their constant difference cancels
    # when we subtract the binocular centre captured at startup or with PS.
    return np.mean(offsets, axis=0)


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
    if len(face.landmark) >= 478:
        return np.array([yaw, pitch, *iris_offset(pt)])
    return np.array([yaw, pitch])


class Controller:
    """Absolute target in hundredths of a degree. None releases the camera."""
    def __init__(self, settings):
        self.settings = settings
        self.center = np.zeros(2)
        self.eye_span = eye_range()
        self.reset()

    def reset(self):
        self.filtered = np.zeros(2)
        self.previous = None
        self.last = None
        self.neutral = []
        self.eye_samples = []
        self.eye_center = None
        self.eye_time = -math.inf
        self.eye_turn = np.zeros(2)
        self.ready = False

    def update(self, sample, now):
        if sample is None or not np.isfinite(sample[:2]).all():
            self.last = None
            self.previous = None
            self.neutral.clear()
            self.eye_samples.clear()
            self.eye_turn = np.zeros(2)
            return None
        eye = sample[2:4] if len(sample) >= 4 else np.array([sample[2] if len(sample) == 3 else np.nan, 0.])
        sample = sample[:2]
        if not self.ready:
            # One quiet, forward-facing interval at startup or after PS.
            # Do not silently recalibrate on blinks or face reacquisition.
            if self.neutral and (now - self.neutral[-1][0] > .17 or
                    max(abs(sample - self.neutral[0][1])) > 3):
                self.neutral.clear()
                self.eye_samples.clear()
            if np.isfinite(eye).all():
                self.eye_samples.append(eye)
            self.neutral.append((now, sample.copy()))
            if len(self.neutral) < 6 or now - self.neutral[0][0] < .30:
                return None
            frames = np.array([x for _, x in self.neutral])
            self.center = np.median(frames, axis=0)
            if len(self.eye_samples) >= 3:
                self.eye_center = np.median(self.eye_samples, axis=0)
            self.eye_samples.clear()
            self.neutral.clear()
            self.ready = True
        dt = .033 if self.last is None else min(.10, max(0., now - self.last))
        self.last = now
        s = self.settings
        delta = sample - self.center
        # Ease out of the dead zone over two degrees without a jump in gain.
        distance = np.maximum(0., abs(delta) - s["dead"])
        if s["dead"]:
            distance *= np.minimum(1., distance / 2.) * (2. - np.minimum(1., distance / 2.))
        target = np.sign(delta) * distance * np.array([s["head"], s["pitchGain"]]) / 100
        if s["gaze"] and self.eye_center is not None:
            # Median rejects isolated landmark errors. Hold through short blinks.
            if np.isfinite(eye).all():
                if now - self.eye_time > .16:
                    self.eye_samples.clear()
                self.eye_time = now
                self.eye_samples.append(eye)
                self.eye_samples = self.eye_samples[-3:]
                if len(self.eye_samples) == 3:
                    offset = (self.eye_center - np.median(self.eye_samples, axis=0)) / np.array([self.eye_span, -.055])
                    amount = np.clip((abs(offset) - .42) / .58, 0., 1.)
                    self.eye_turn = np.sign(offset) * amount * amount * (3 - 2 * amount)
            elif now - self.eye_time > .16:
                self.eye_turn = np.zeros(2)
            fade = max(0., 1. - abs(delta[0]) / 12.)
            target[0] += self.eye_turn[0] * s["gaze"] * fade
            if not s["gazeHorizontal"]:
                target[1] += self.eye_turn[1] * s["gaze"] * fade
        limits = np.array([s["yaw"], 0 if s["horizontal"] else s["pitch"]])
        target = np.clip(target, -limits, limits)
        # Only wait for confirmation on an implausibly large single-frame jump.
        if self.previous is not None and dt < .10:
            jump = abs(target - self.previous) > max(30., 1000 * dt)
            self.previous = target
            target = np.where(jump & (abs(target - self.filtered) > 30.), self.filtered, target)
        else:
            self.previous = target
        # Keep small movements steady while responding to a turn immediately.
        error = target - self.filtered
        tau = np.maximum(15., s["smooth"] / (1. + abs(error) / 4.))
        self.filtered += error * (1. - np.exp(-1000 * dt / tau))
        self.filtered = np.clip(self.filtered, -limits, limits)
        self.filtered[(target == 0) & (abs(self.filtered) < .15)] = 0
        return tuple(np.rint(self.filtered * 100).astype(int))


def cameras():
    return list(enumerate_cameras(cv2.CAP_DSHOW))


def camera_id(device):
    # DirectShow indices may change when another camera is unplugged.
    return device.path or f"{device.name}:{device.index}"


def preferred_camera(devices):
    try:
        saved = json.loads(PROFILE.read_text(encoding="utf-8")).get("cameraId")
    except (OSError, ValueError, AttributeError):
        saved = None
    if saved:
        return next((d for d in devices if camera_id(d) == saved), None)
    return devices[0] if len(devices) == 1 else None


class Camera:
    def __init__(self, eyes=False, device=None):
        if device is None:
            device = preferred_camera(cameras())
        if device is None:
            raise RuntimeError(localize("Выберите камеру в настройках обзора."))
        self.device = device
        self.cap = cv2.VideoCapture(device.index, cv2.CAP_DSHOW)
        try:
            if not self.cap.isOpened():
                raise RuntimeError(localize("Камера занята или недоступна. Проверьте доступ в Windows."))
            self.cap.set(cv2.CAP_PROP_FRAME_WIDTH, 640)
            self.cap.set(cv2.CAP_PROP_FRAME_HEIGHT, 480)
            self.mesh = mp.solutions.face_mesh.FaceMesh(max_num_faces=1, refine_landmarks=eyes,
                                                       min_detection_confidence=.6, min_tracking_confidence=.6)
        except Exception:
            self.cap.release()
            raise

    def read(self):
        ok, image = self.cap.read()
        stamp = ctypes.c_longlong()
        ctypes.windll.kernel32.QueryPerformanceCounter(ctypes.byref(stamp))
        if not ok:
            raise RuntimeError(localize("Не удалось получить кадр с камеры."))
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
        setup(calibrate="--calibrate-eyes" in sys.argv)
        return
    if "--probe" in sys.argv:
        camera = Camera()
        try:
            for _ in range(10):
                stamp, frame, _ = camera.read()
            print(camera.device.name, frame.shape, stamp)
        finally:
            camera.close()
        return
    settings = profile()
    camera = Camera(eyes=settings["gaze"] > 0)
    try:
        stream(camera, Controller(settings))
    finally:
        camera.close()


if __name__ == "__main__":
    try:
        main()
    except Exception as error:
        print("error", str(error).splitlines()[0], flush=True)
        sys.exit(1)
