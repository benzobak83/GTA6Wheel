import ctypes
import json
import time
import tkinter as tk
from tkinter import messagebox, ttk

from PIL import Image, ImageTk
import numpy as np

from tracker import PROFILE, TARGETS, OPTIONS, Camera, Controller, profile, tr


class Setup:
    def __init__(self, root, camera):
        self.root, self.camera = root, camera
        self.canvas = None
        try:
            self.settings, self.points = profile()
        except (ValueError, KeyError, TypeError, OverflowError):
            # Keep damaged settings untouched until the user saves a replacement.
            self.settings = {key: opt[0] for key, opt in OPTIONS.items()}
            self.points = None
        self.control = Controller(self.settings, self.points) if self.points is not None else None
        root.title("GTA6Wheel  ·  GENERAL WEBCAM")
        root.resizable(False, False)
        panel = ttk.Frame(root, padding=18)
        panel.pack()
        ttk.Label(panel, text=tr("Head and gaze tracking", "Обзор за рулём"), font=("Segoe UI", 16, "bold")).grid(
            row=0, column=0, sticky="w")
        self.preview = ttk.Label(panel)
        self.preview.grid(row=1, column=0, padx=(0, 20))
        options = ttk.Frame(panel)
        options.grid(row=1, column=1, sticky="nw")
        for key, (default, low, high, label) in OPTIONS.items():
            scale = tk.Scale(options, label=label, orient="horizontal", length=212,
                             from_=low, to=high, showvalue=True, highlightthickness=0,
                             command=lambda value, k=key: self.settings.update({k: int(value)}))
            scale.set(self.settings[key])
            scale.pack()
        self.status = ttk.Label(panel, font=("Segoe UI", 10, "bold"))
        self.status.grid(row=2, column=0, sticky="w", pady=6)
        self.quality = ttk.Label(panel)
        self.quality.grid(row=3, column=0, columnspan=2, sticky="w")
        self.center = ttk.Button(panel, text=tr("Recenter", "Задать центр"), command=lambda: self.control.reset())
        self.center.grid(row=2, column=1, sticky="e")
        instructions = tr(
            "Sit as you would while driving. Follow the dot with your eyes and keep your head straight.\n"
            "Press Esc to exit calibration. Frames stay in your computer's memory.",
            "Сядьте как за рулём. Во время калибровки следите глазами за точкой, держите голову прямо.\n"
            "Для выхода из калибровки нажмите Esc. Кадры остаются в памяти компьютера.")
        ttk.Label(panel, text=instructions, wraplength=660).grid(
            row=4, column=0, columnspan=2, sticky="w", pady=12)
        ttk.Button(panel, text=tr("Nine-point calibration", "Калибровка по 9 точкам"),
                   command=self.begin).grid(row=5, column=0, sticky="w")
        self.save = ttk.Button(panel, text=tr("Save and close", "Сохранить и закрыть"), command=self.finish)
        self.save.grid(row=5, column=1, sticky="e")
        self.refresh()
        self.tick()

    def refresh(self):
        self.save.configure(state="normal" if self.control is not None else "disabled")
        self.center.configure(state="normal" if self.control is not None else "disabled")
        text = tr("Calibration required", "Нужна калибровка")
        if self.control is not None:
            x, y = self.control.usable
            text = tr("Horizontal and vertical gaze", "Глаза по горизонтали и вертикали") if x and y else (
                tr("Horizontal gaze only", "Глаза только по горизонтали") if x else
                tr("Vertical gaze only", "Глаза только по вертикали") if y else tr("Head only", "Только голова"))
            if not (x and y):
                text += tr("   ·   Weak gaze signal. Improve the lighting and repeat calibration.",
                           "   ·   Слабый сигнал глаз. Улучшите освещение и повторите калибровку.")
        self.quality.config(text=text)

    def begin(self):
        self.window = tk.Toplevel(self.root)
        self.window.attributes("-fullscreen", True)
        self.window.bind("<Escape>", self.cancel)
        self.window.protocol("WM_DELETE_WINDOW", self.cancel)
        self.canvas = tk.Canvas(self.window, bg="#142729", highlightthickness=0)
        self.canvas.pack(fill="both", expand=True)
        self.window.focus_set()
        self.samples, self.collected = [], []
        self.changed = time.monotonic()

    def cancel(self, event=None):
        self.canvas = None
        self.window.destroy()
        if self.control is not None:
            self.control.reset()

    def calibrate(self, data, now):
        if data is not None and not np.isfinite(data).all():
            data = None
        i = len(self.collected)
        w, h = self.canvas.winfo_width(), self.canvas.winfo_height()
        x, y = (TARGETS[i] * .39 + .5) * [w, h]
        self.canvas.delete("all")
        color = "#62e9ac" if data is not None else "#ffae85"
        self.canvas.create_oval(x-19, y-19, x+19, y+19, outline=color, width=3)
        self.canvas.create_oval(x-5, y-5, x+5, y+5, fill="white", outline="")
        label = f"{i+1} / 9" if data is not None else tr("Eyes not detected", "Глаза не видны")
        self.canvas.create_text(w/2, h*.96, text=label + tr("    ·    Esc to cancel", "    ·    Esc для отмены"), fill="white",
                                font=("Segoe UI", 13))
        if now - self.changed > .7 and data is not None:
            self.samples.append(data)
        if len(self.samples) >= 10 and now - self.changed >= 1.35:
            self.collected.append(np.median(self.samples, axis=0))
            self.samples = []
            self.changed = now
            if len(self.collected) == 9:
                self.points = np.array(self.collected)
                self.control = Controller(self.settings, self.points)
                self.cancel()
                self.refresh()

    def tick(self):
        try:
            _, rgb, data = self.camera.read()
        except Exception as error:
            messagebox.showerror("GENERAL WEBCAM", str(error), parent=self.root)
            self.root.destroy()
            return
        now = time.monotonic()
        if self.canvas is not None:
            self.calibrate(data, now)
        else:
            image = Image.fromarray(rgb[:, ::-1]).resize((448, 336))
            self.image = ImageTk.PhotoImage(image)
            self.preview.configure(image=self.image)
            label = tr("Face not detected", "Лицо не видно") if data is None else (
                tr("Eyes detected", "Глаза видны") if np.isfinite(data).all() else tr("Head detected", "Вижу голову"))
            if self.control is not None:
                pose = self.control.update(data, now)
                if pose is not None:
                    yaw, pitch = pose
                    head = data[2] - self.control.center[2]
                    label = tr(f"Head {head:+.1f}°   ·   Yaw {yaw/100:+.1f}°   ·   Pitch {pitch/100:+.1f}°",
                               f"Голова {head:+.1f}°   ·   Обзор {yaw/100:+.1f}°   ·   Наклон {pitch/100:+.1f}°")
                elif data is not None:
                    label = tr("Look straight ahead while the tracker centers…", "Смотрите прямо, определяю центр…")
            self.status.config(text=label)
        self.root.after(10, self.tick)

    def finish(self):
        PROFILE.parent.mkdir(parents=True, exist_ok=True)
        temp = PROFILE.with_suffix(".tmp")
        temp.write_text(json.dumps(dict(self.settings, points=self.points.tolist())), encoding="utf-8")
        temp.replace(PROFILE)
        self.root.destroy()


def setup():
    ctypes.windll.user32.SetProcessDPIAware()
    root = tk.Tk()
    root.withdraw()
    camera = Camera()
    try:
        ui = Setup(root, camera)
        root.deiconify()
        root.mainloop()
    finally:
        camera.close()
