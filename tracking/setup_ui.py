import ctypes
import json
import math
import statistics
import tempfile
from pathlib import Path
import time
import tkinter as tk
from tkinter import messagebox, ttk

from PIL import Image, ImageTk


from tracker import PROFILE, OPTIONS, Camera, Controller, camera_id, cameras, preferred_camera, calibrated_span, localize, profile


def save_profile(changes):
    PROFILE.parent.mkdir(parents=True, exist_ok=True)
    try:
        data = json.loads(PROFILE.read_text(encoding="utf-8")) if PROFILE.exists() else {}
    except json.JSONDecodeError:
        data = {}
    if not isinstance(data, dict):
        data = {}
    data.update(changes)
    with tempfile.NamedTemporaryFile(dir=PROFILE.parent, delete=False) as temp:
        path = Path(temp.name)
    try:
        path.write_text(json.dumps(data, allow_nan=False), encoding="utf-8")
        path.replace(PROFILE)
    finally:
        path.unlink(missing_ok=True)


class EyeCalibration:
    # Start at centre, then traverse the perimeter. Store in row-major order.
    order = (4, 0, 1, 2, 5, 8, 7, 6, 3)

    def __init__(self, root, done, camera, gaze=0):
        self.camera_id = camera_id(camera)
        self.done = done
        self.gaze = gaze
        self.window = tk.Toplevel(root)
        self.window.title(localize("Калибровка глаз по 9 точкам"))
        self.window.attributes("-fullscreen", True)
        self.canvas = tk.Canvas(self.window, bg="#10232c", highlightthickness=0)
        self.canvas.pack(fill="both", expand=True)
        self.window.bind("<Escape>", lambda _: self.close())
        self.window.protocol("WM_DELETE_WINDOW", self.close)
        self.window.bind("<space>", lambda _: self.start())
        self.window.bind("<Button-1>", lambda _: self.start())
        self.window.focus_force()
        self.index = -1
        self.points = [None] * 9
        self.samples = []
        self.origin = None
        self.last_good = None

    def close(self, saved=False):
        self.window.destroy()
        self.done(saved)

    def start(self):
        if self.index == -1:
            self.index = 0
            self.changed = time.monotonic()

    def tick(self, sample, now):
        c = self.canvas
        w, h = c.winfo_width(), c.winfo_height()
        c.delete("all")
        valid = sample is not None and len(sample) >= 3 and all(map(math.isfinite, sample))
        if self.index == -1:
            c.create_text(w/2, h*.39, text=localize("Калибровка глаз по 9 точкам"),
                          fill="white", font=("Segoe UI", 24, "bold"))
            c.create_text(w/2, h*.49, text=localize("Держите голову прямо и следите за точкой только глазами."),
                          fill="white", font=("Segoe UI", 15))
            c.create_text(w/2, h*.59, text=localize("Пробел или щелчок — начать  ·  Esc — отменить"),
                          fill="#76e5c1", font=("Segoe UI", 14))
            return
        slot = self.order[self.index]
        x, y = (.11 + .39 * (slot % 3)) * w, (.11 + .39 * (slot // 3)) * h
        warning = ""
        if sample is None:
            warning = localize("Лицо не видно")
        elif not valid:
            warning = localize("Не вижу оба глаза")
        elif self.origin is not None and max(abs(sample[:2] - self.origin)) > 4:
            warning = localize("Верните голову в исходное положение")
        if warning and self.last_good is not None and now - self.last_good > .45:
            self.samples.clear()
            self.changed = now
            self.last_good = None
        elif not warning and now - self.changed >= .55:
            self.last_good = now
            self.samples.append(sample.copy())
        color = "#ffb27b" if warning else "#76e5c1"
        c.create_oval(x-22, y-22, x+22, y+22, outline="#34515e", width=4)
        c.create_arc(x-22, y-22, x+22, y+22, start=90, extent=-359*len(self.samples)/10,
                     style=tk.ARC, outline=color, width=4)
        c.create_oval(x-7, y-7, x+7, y+7, fill=color, outline="")
        c.create_text(w/2, h*.965, text=f"{self.index+1} / 9    {warning}    Esc",
                      fill=color, font=("Segoe UI", 13))
        if len(self.samples) < 10:
            return
        if self.origin is None:
            self.origin = [statistics.median(s[i] for s in self.samples) for i in (0, 1)]
        self.points[slot] = float(statistics.median(s[2] for s in self.samples))
        self.samples.clear()
        self.last_good = None
        self.index += 1
        self.changed = now
        if self.index == 9:
            self.complete()

    def complete(self):
        title = localize("Калибровка глаз по 9 точкам")
        if calibrated_span(self.points) is None:
            if messagebox.askretrycancel(title, localize("Не удалось различить взгляд влево и вправо. Повторить?"),
                                         parent=self.window):
                self.index = -1
                self.origin = None
                return
            self.close()
            return
        enable = not self.gaze
        prompt = ("Сохранить калибровку и включить доворот глазами на 4°?" if enable else
                  "Все 9 точек измерены. Сохранить калибровку?")
        if not messagebox.askokcancel(title, localize(prompt),
                                      parent=self.window):
            self.close()
            return
        try:
            changes = {"eyePoints": self.points, "cameraId": self.camera_id}
            if enable:
                changes["gaze"] = 4
            save_profile(changes)
        except (OSError, ValueError) as error:
            messagebox.showerror(title, str(error), parent=self.window)
            self.close()
            return
        self.close(True)


class Setup:
    def __init__(self, root, calibrate=False):
        self.root, self.camera = root, None
        self.calibration = None
        self.standalone = calibrate
        try:
            self.settings = profile()
        except (ValueError, KeyError, TypeError, OverflowError):
            # Keep damaged settings untouched until the user saves a replacement.
            self.settings = {key: opt[0] for key, opt in OPTIONS.items()}
        self.control = Controller(self.settings)
        root.title("GTA6Wheel  ·  " + localize("Обзор за рулём"))
        root.resizable(False, False)
        panel = ttk.Frame(root, padding=18)
        panel.pack()
        toolbar = ttk.Frame(panel)
        toolbar.grid(row=0, column=0, sticky="w", pady=(0, 8))
        ttk.Label(toolbar, text=localize("Камера")).pack(side="left")
        self.selector = ttk.Combobox(toolbar, state="readonly", width=33)
        self.selector.pack(side="left", padx=8)
        self.selector.bind("<<ComboboxSelected>>", self.switch)
        ttk.Button(toolbar, text=localize("Обновить список"), command=self.refresh).pack(side="left")
        self.preview = ttk.Label(panel)
        self.preview.grid(row=1, column=0, padx=(0, 20))
        options = ttk.Frame(panel)
        options.grid(row=1, column=1, sticky="nw")
        for key, (default, low, high, label) in OPTIONS.items():
            if key == "gazeHorizontal":
                self.gaze_horizontal = tk.IntVar(value=self.settings[key])
                ttk.Checkbutton(options, text=label, variable=self.gaze_horizontal,
                                command=self.toggle_horizontal).pack(anchor="w", pady=4)
                continue
            if key == "horizontal":
                self.horizontal = tk.IntVar(value=self.settings[key])
                ttk.Checkbutton(options, text=label, variable=self.horizontal,
                                command=self.toggle_horizontal).pack(anchor="w", pady=4)
                continue
            scale = tk.Scale(options, label=label, orient="horizontal", length=212,
                             from_=low, to=high, showvalue=True, highlightthickness=0,
                             command=lambda value, k=key: self.settings.update({k: int(value)}))
            scale.set(self.settings[key])
            scale.pack()
            if key == "pitch":
                self.pitch = scale
            if key == "pitchGain":
                self.pitch_gain = scale
            if key == "gaze":
                self.gaze = scale
        self.toggle_horizontal()
        self.status = ttk.Label(panel, font=("Segoe UI", 10, "bold"))
        self.status.grid(row=2, column=0, sticky="w", pady=6)
        self.center = ttk.Button(panel, text=localize("Задать центр"), command=lambda: self.control.reset())
        self.center.grid(row=2, column=1, sticky="e")
        ttk.Label(panel, text=localize("Сядьте как за рулём и смотрите прямо. Для повторной центровки в игре удерживайте PS 0,75 с.")).grid(
            row=4, column=0, columnspan=2, sticky="w", pady=12)
        self.save = ttk.Button(panel, text=localize("Сохранить и закрыть"), command=self.finish)
        self.save.grid(row=5, column=1, sticky="e")
        self.calibrate = ttk.Button(panel, text=localize("Калибровать глаза…"), command=self.begin)
        self.calibrate.grid(row=5, column=0, sticky="w")
        self.refresh()

    def disconnect(self):
        if self.camera is not None:
            self.camera.close()
            self.camera = None
        self.preview.configure(image="")
        for button in (self.save, self.calibrate, self.center):
            button.configure(state="disabled")

    def refresh(self):
        self.disconnect()
        self.devices = cameras()
        self.selector.set("")
        self.selector.configure(values=[f"{i}. {d.name}" for i, d in enumerate(self.devices, 1)])
        device = preferred_camera(self.devices)
        if device is None:
            self.status.configure(text=localize("Выберите камеру.") if self.devices else
                                  localize("Подключите камеру и обновите список."))
            return
        self.selector.current(self.devices.index(device))
        self.switch()

    def switch(self, event=None):
        self.disconnect()
        try:
            self.camera = Camera(eyes=True, device=self.devices[self.selector.current()])
            self.control.reset()
            for button in (self.save, self.calibrate, self.center):
                button.configure(state="normal")
            if self.standalone:
                self.begin()
        except Exception as error:
            self.disconnect()
            self.status.configure(text=str(error))

    def begin(self):
        self.root.withdraw()
        self.calibration = EyeCalibration(self.root, self.calibration_done, self.camera.device, self.settings["gaze"])

    def calibration_done(self, saved):
        self.calibration = None
        if saved and not self.settings["gaze"]:
            self.settings["gaze"] = 4
            self.gaze.set(4)
        if self.standalone:
            self.root.destroy()
        else:
            self.control = Controller(self.settings)
            self.root.deiconify()

    def toggle_horizontal(self):
        self.settings["gazeHorizontal"] = self.gaze_horizontal.get()
        self.settings["horizontal"] = self.horizontal.get()
        self.pitch.configure(state="disabled" if self.horizontal.get() else "normal")
        self.pitch_gain.configure(state=self.pitch["state"])

    def tick(self):
        if self.camera is None:
            self.root.after(200, self.tick)
            return
        try:
            _, rgb, data = self.camera.read()
        except Exception as error:
            self.disconnect()
            if self.calibration is not None:
                self.standalone = False
                self.calibration.close()
            self.status.configure(text=str(error))
            self.root.after(200, self.tick)
            return
        now = time.monotonic()
        if self.calibration is not None:
            self.calibration.tick(data, now)
            if self.calibration is not None or not self.standalone:
                self.root.after(10, self.tick)
            return
        image = Image.fromarray(rgb[:, ::-1]).resize((448, 336))
        self.image = ImageTk.PhotoImage(image)
        self.preview.configure(image=self.image)
        pose = self.control.update(data, now)
        label = localize("Лицо не видно") if data is None else localize("Смотрите прямо, определяю центр…")
        if pose is not None:
            yaw, pitch = pose
            label = localize("Голова {0:+.1f}°   ·   Обзор {1:+.1f}°   ·   Наклон {2:+.1f}°").format(
                data[0] - self.control.center[0], yaw / 100, pitch / 100)
        self.status.config(text=label)
        self.root.after(10, self.tick)

    def finish(self):
        save_profile({**self.settings, "cameraId": camera_id(self.camera.device)})
        self.root.destroy()


def setup(calibrate=False):
    ctypes.windll.user32.SetProcessDPIAware()
    root = tk.Tk()
    root.withdraw()
    ui = Setup(root, calibrate)
    try:
        if ui.calibration is None:
            root.deiconify()
        ui.tick()
        root.mainloop()
    finally:
        if ui.camera is not None:
            ui.camera.close()
