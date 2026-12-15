import tempfile
import unittest
from types import SimpleNamespace
from pathlib import Path
from unittest.mock import patch

import numpy as np

import tracker
from tracker import Controller


class TrackingTests(unittest.TestCase):
    def setUp(self):
        self.settings = {key: opt[0] for key, opt in tracker.OPTIONS.items()}
        self.controller = Controller(self.settings)

    def settle(self, sample, frames=60):
        result = None
        for _ in range(frames):
            self.now += 1 / 30
            result = self.controller.update(sample, self.now)
        return result

    def start(self):
        self.now = 0
        self.assertIsNone(self.settle(np.zeros(2), 5))
        self.assertEqual(self.settle(np.zeros(2)), (0, 0))

    def test_absolute_hold_reverse_and_return(self):
        self.start()
        for direction in [-1, 1]:
            turned = np.array([direction * 20., 0])
            self.assertEqual(self.settle(turned), (direction * 5400, 0))
            self.assertEqual(self.settle(turned, 180), (direction * 5400, 0))
        self.assertEqual(self.settle(np.zeros(2)), (0, 0))

    def test_gaze_horizontal_independent_of_head(self):
        self.now = 0
        self.settings.update(gaze=4, pitchGain=100, dead=0)
        self.settle(np.zeros(4))
        sample = np.array([0., 3., -.2, .08])
        self.assertEqual(self.settle(sample), (400, 300))
        self.settings["gazeHorizontal"] = 0
        self.assertEqual(self.settle(sample), (400, 700))
        self.settings["horizontal"] = 1
        self.assertEqual(self.settle(sample), (400, 0))

    def test_horizontal_default_and_toggle(self):
        self.start()
        self.assertEqual(self.settings["horizontal"], 0)
        self.settings["horizontal"] = 1
        sample = np.array([20., -30.])
        self.assertEqual(self.settle(sample), (5400, 0))
        self.assertEqual(self.settle(np.zeros(2)), (0, 0))
        self.settings["horizontal"] = 0
        self.assertEqual(self.settle(sample), (5400, -504))
        self.settings["horizontal"] = 1
        self.assertEqual(self.settle(sample, 1), (5400, 0))

    def test_neutral_zone(self):
        self.start()
        self.assertEqual(self.settle(np.array([2., 0.])), (0, 0))
        self.assertAlmostEqual(self.settle(np.array([3., 0.]))[0], 225, delta=1)

    def test_head_limits_and_one_to_one(self):
        self.settings["horizontal"] = 0
        self.start()
        self.assertEqual(self.settle(np.array([60., -30.])), (11000, -504))
        self.settings.update(head=100, dead=0, pitch=0)
        self.assertEqual(self.settle(np.array([-18., 10.])), (-1800, 0))
        self.settings["pitch"] = 25
        self.assertEqual(self.settle(np.array([-18., 10.])), (-1800, 180))

    def test_blink_preserves_head_and_missing_face_releases(self):
        self.start()
        sample = np.array([-20., 0])
        self.assertEqual(self.settle(sample), (-5400, 0))
        self.assertIsNone(self.settle(None))
        self.assertEqual(self.settle(sample), (-5400, 0))
        self.assertEqual(self.settle(np.zeros(2)), (0, 0))

    def test_single_bad_frame_and_short_blink(self):
        self.settings["horizontal"] = 1
        self.start()
        self.assertEqual(self.settle(np.array([40., -20.]), 1), (0, 0))
        self.assertEqual(self.settle(np.zeros(2), 3), (0, 0))
        glance = self.settle(np.zeros(2))
        closed = np.array([0., 0.])
        self.assertEqual(self.settle(closed, 4), glance)
        self.assertEqual(self.settle(closed), (0, 0))

    def test_center_capture_and_recenter(self):
        self.now = 0
        new_center = np.array([-8., 7.])
        self.assertEqual(self.settle(new_center), (0, 0))
        self.assertEqual(self.settle(new_center + [1., -1.]), (0, 0))
        self.assertEqual(self.settle(new_center + [20., 0]), (5400, 0))
        self.controller.reset()
        self.assertEqual(self.settle(np.zeros(2)), (0, 0))

    def test_landmark_pose_has_correct_sign_and_scale_during_blink(self):
        from types import SimpleNamespace
        for angle in (-30, 0, 20):
            a = np.radians(angle)
            landmarks = [SimpleNamespace(x=.5, y=.5, z=0.) for _ in range(468)]
            for i, size in [(33,-.1), (263,.1), (127,-.12), (356,.12)]:
                landmarks[i].x += size * np.cos(a)
                landmarks[i].z -= size * np.sin(a)
            landmarks[10].y -= .15
            landmarks[152].y += .15
            raw = tracker.features(SimpleNamespace(landmark=landmarks), 640, 480)
            np.testing.assert_allclose(raw, [angle, 0], atol=.01)

    def test_setup_with_simulated_camera(self):
        import tkinter as tk
        import setup_ui

        devices = []

        class FakeCamera:
            def __init__(self, eyes, device):
                self.device = device
                self.closed = False

            def close(self):
                self.closed = True

            def read(self):
                return 1, np.zeros((480, 640, 3), dtype=np.uint8), np.zeros(2)

        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "look.json"
            with patch.object(tracker, "PROFILE", path), patch.object(setup_ui, "PROFILE", path):
                root = tk.Tk()
                root.withdraw()
                with patch.object(setup_ui, "cameras", return_value=devices), patch.object(setup_ui, "Camera", FakeCamera):
                    window = setup_ui.Setup(root)
                    self.assertIsNone(window.camera)
                    devices.append(SimpleNamespace(name="Webcam", path="a", index=0))
                    window.refresh()
                    first = window.camera
                    self.assertIs(first.device, devices[0])
                    devices.append(SimpleNamespace(name="Webcam", path="b", index=1))
                    window.refresh()
                    self.assertTrue(first.closed)
                    self.assertIsNone(window.camera)
                    window.selector.current(0)
                    with patch.object(setup_ui, "Camera", side_effect=RuntimeError("busy")):
                        window.switch()
                    self.assertIsNone(window.camera)
                    self.assertEqual(window.status["text"], "busy")
                    self.assertTrue(window.save.instate(["disabled"]))
                    window.selector.current(1)
                    window.switch()
                    window.tick()
                    self.assertIs(window.camera.device, devices[1])
                self.assertEqual(str(window.pitch["state"]), "normal")
                window.horizontal.set(1)
                window.toggle_horizontal()
                self.assertEqual(str(window.pitch["state"]), "disabled")
                window.horizontal.set(0)
                window.toggle_horizontal()
                self.assertEqual(str(window.pitch["state"]), "normal")
                window.finish()
                devices[0].index, devices[1].index = 1, 0
                with patch.object(tracker, "cameras", return_value=devices[::-1]), \
                     patch.object(tracker.cv2, "VideoCapture") as capture, \
                     patch.object(tracker.mp.solutions.face_mesh, "FaceMesh"):
                    camera = tracker.Camera()
                    capture.assert_called_once_with(0, tracker.cv2.CAP_DSHOW)
                    camera.close()
                self.assertIs(tracker.preferred_camera(devices[::-1]), devices[1])
                self.assertIsNone(tracker.preferred_camera(devices[:1]))
                self.assertEqual(tracker.profile()["horizontal"], 0)
                import json
                old = json.loads(path.read_text())
                del old["horizontal"]
                path.write_text(json.dumps(old))
                self.assertEqual(tracker.profile()["horizontal"], 0)


if __name__ == "__main__":
    unittest.main()
