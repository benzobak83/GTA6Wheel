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

    def test_horizontal_and_vertical_signs(self):
        for target in [1, 3, 5, 7]:
            c = self.controller
            c.reset()
            c.update(points()[4], 0)
            for i in range(1, 10):
                out = c.update(points()[target], i / 30)
            np.testing.assert_array_equal(np.sign(out), TARGETS[target])
            self.assertLessEqual(np.linalg.norm(out), 32767 * .52 + 1)

    def test_blink_loss_and_reacquisition(self):
        c = self.controller
        c.update(points()[4], 0)
        head = np.array([0, 0, .16, 0])
        self.assertGreater(c.update(head, .1)[0], 0)
        self.assertEqual(c.update(None, .12), (0, 0))
        self.assertEqual(c.update(head, .15), (0, 0))
        c.update(points()[4], .18)
        self.assertEqual(c.update(head, .5), (0, 0))

    def test_limit_then_return_to_center(self):
        c = self.controller
        c.update(points()[4], 0)
        for i in range(1, 32):
            out = c.update(points()[5], i / 30)
        self.assertEqual(out, (0, 0))
        for i in range(32, 51):
            self.assertEqual(c.update(points()[4], i / 30), (0, 0))
        self.assertGreater(c.update(points()[5], 1.8)[0], 0)

    def test_vertical_offset_never_locks_horizontal_look(self):
        c = self.controller
        c.update(points()[7], 0)
        for i in range(1, 13):
            x, y = c.update(points()[8], i / 30)
        self.assertGreater(x, 15000)
        self.assertEqual(y, 0)
        for i in range(13, 30):
            self.assertEqual(c.update(points()[7], i / 30), (0, 0))
        for i in range(30, 42):
            x, y = c.update(points()[6], i / 30)
        self.assertLess(x, -15000)
        self.assertEqual(y, 0)

    def test_expired_pitch_does_not_consume_yaw_pulse(self):
        c = self.controller
        c.update(points()[4], 0)
        for i in range(1, 26):
            out = c.update(points()[7], i / 30)
        self.assertEqual(out, (0, 0))
        for i in range(26, 38):
            x, y = c.update(points()[8], i / 30)
        self.assertGreater(x, 15000)
        self.assertEqual(y, 0)

    def test_turning_head_while_looking_back_at_screen(self):
        c = self.controller
        c.update(points()[4], 0)
        for i in range(1, 12):
            x, y = c.update(np.array([.08, 0, .14, 0]), i / 30)
        self.assertGreater(x, 15000)
        self.assertEqual(y, 0)

    def test_sensitivity_and_speed_limits_still_apply(self):
        c = self.controller
        self.settings.update(eyes=0, head=0)
        c.update(points()[4], 0)
        for i in range(1, 10):
            self.assertEqual(c.update(np.array([.08, .045, .16, .12]), i / 30), (0, 0))
        self.settings.update(eyes=150, speed=25)
        for i in range(10, 20):
            out = c.update(points()[8], i / 30)
            self.assertLessEqual(np.linalg.norm(out), 32767 * .25 + 1)
        self.assertGreater(min(out), 0)
        self.assertEqual(c.update(points()[4], 20 / 30), (0, 0))

    def test_poor_calibration_keeps_head_input(self):
        c = Controller(self.settings, np.zeros((9, 4)))
        self.assertFalse(c.usable.any())
        c.update(np.zeros(4), 0)
        self.assertEqual(c.update(points()[5], .1), (0, 0))
        self.assertLess(c.update(np.array([0, 0, -.16, 0]), .2)[0], 0)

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
