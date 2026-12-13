import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import numpy as np

import tracker
from tracker import Controller, TARGETS


def points():
    return np.column_stack((TARGETS * [-.08, .045], np.zeros((9, 2))))


class TrackingTests(unittest.TestCase):
    def setUp(self):
        self.settings = {key: opt[0] for key, opt in tracker.OPTIONS.items()}
        self.controller = Controller(self.settings, points())

    def settle(self, sample, frames=30):
        result = None
        for _ in range(frames):
            self.now += 1 / 30
            result = self.controller.update(sample, self.now)
        return result

    def start(self):
        self.now = 0
        self.assertIsNone(self.settle(points()[4], 5))
        self.assertEqual(self.settle(points()[4]), (0, 0))

    def test_absolute_hold_reverse_and_return(self):
        self.start()
        for direction in [-1, 1]:
            turned = np.array([0, 0, direction * 20., 0])
            self.assertEqual(self.settle(turned), (direction * 5400, 0))
            self.assertEqual(self.settle(turned, 180), (direction * 5400, 0))
        self.assertEqual(self.settle(points()[4]), (0, 0))

    def test_eye_only_glances_and_pitch_signs(self):
        self.start()
        self.assertEqual(self.settle(points()[1]), (0, 0))
        self.settings["gazeHorizontal"] = 0
        for idx in (1, 3, 5, 7):
            result = self.settle(points()[idx])
            np.testing.assert_array_equal(np.sign(result), TARGETS[idx])
            self.assertEqual(self.settle(points()[4]), (0, 0))

    def test_turning_head_while_looking_back_at_screen(self):
        self.start()
        self.assertEqual(self.settle(np.array([.08, .045, 25., 0])), (6900, 0))

    def test_head_limits_and_one_to_one(self):
        self.start()
        self.assertEqual(self.settle(np.array([0, 0, 60., -30.])), (8500, -2500))
        self.settings.update(head=100, eyes=0, dead=0, pitch=0)
        self.assertEqual(self.settle(np.array([.08, 0, -18., 10.])), (-1800, 0))
        self.settings["pitch"] = 25
        self.assertEqual(self.settle(np.array([.08, 0, -18., 10.])), (-1800, 1000))

    def test_blink_preserves_head_and_missing_face_releases(self):
        self.start()
        sample = np.array([np.nan, np.nan, -20., 0])
        self.assertEqual(self.settle(sample), (-5400, 0))
        self.assertIsNone(self.settle(None))
        self.assertEqual(self.settle(sample), (-5400, 0))
        self.assertEqual(self.settle(points()[4]), (0, 0))

    def test_center_capture_and_recenter(self):
        self.now = 0
        new_center = np.array([0, 0, -8., 7.])
        self.assertEqual(self.settle(new_center), (0, 0))
        self.assertEqual(self.settle(new_center + [0, 0, 1., -1.]), (0, 0))
        self.assertEqual(self.settle(new_center + [0, 0, 20., 0]), (5400, 0))
        self.controller.reset()
        self.assertEqual(self.settle(points()[4]), (0, 0))

    def test_head_survives_bad_gaze_calibration(self):
        self.controller = Controller(self.settings, np.zeros((9, 4)))
        self.start()
        self.assertFalse(self.controller.usable.any())
        self.assertEqual(self.settle(points()[5]), (0, 0))
        self.assertEqual(self.settle(np.array([0, 0, -12., 0])), (-3000, 0))

    def test_landmark_pose_has_correct_sign_and_scale_during_blink(self):
        from types import SimpleNamespace
        for angle in (-30, 0, 20):
            a = np.radians(angle)
            landmarks = [SimpleNamespace(x=.5, y=.5, z=0.) for _ in range(478)]
            for i, size in [(33,-.1), (263,.1), (127,-.12), (356,.12)]:
                landmarks[i].x += size * np.cos(a)
                landmarks[i].z -= size * np.sin(a)
            landmarks[10].y -= .15
            landmarks[152].y += .15
            raw = tracker.features(SimpleNamespace(landmark=landmarks), 640, 480)
            self.assertTrue(np.isnan(raw[:2]).all())
            np.testing.assert_allclose(raw[2:], [angle, 0], atol=.01)

    def test_setup_with_simulated_camera(self):
        import tkinter as tk
        import setup_ui

        class FakeCamera:
            def read(self):
                return 1, np.zeros((480, 640, 3), dtype=np.uint8), np.zeros(4)

        with tempfile.TemporaryDirectory() as directory:
            path = Path(directory) / "look.json"
            with patch.object(tracker, "PROFILE", path), patch.object(setup_ui, "PROFILE", path):
                root = tk.Tk()
                root.withdraw()
                window = setup_ui.Setup(root, FakeCamera())
                window.begin()
                window.window.withdraw()
                for point in points():
                    for _ in range(10):
                        window.calibrate(point, window.changed + 1.5)
                self.assertTrue(window.control.usable.all())
                window.finish()
                np.testing.assert_array_equal(tracker.profile()[1], points())


if __name__ == "__main__":
    unittest.main()
