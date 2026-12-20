const speed = document.querySelector('#speed');
const sector = document.querySelector('#sector');

function update() {
  // Default steady-state angle from lens_step in plugin/fov.h.
  const x = Math.max(0, Math.min(1, (speed.valueAsNumber - 20) / 140));
  const angle = 90 + 20 * x * x * (3 - 2 * x);
  const half = angle * Math.PI / 360;
  const dx = 190 * Math.sin(half);
  const y = 205 - 190 * Math.cos(half);
  sector.setAttribute('d', `M200 205 L${200-dx} ${y} A190 190 0 0 1 ${200+dx} ${y}Z`);
  document.querySelector('#kmh').value = speed.value;
  document.querySelector('#angle').value = angle.toLocaleString(document.documentElement.lang, {maximumFractionDigits: 1}) + '°';
}

speed.addEventListener('input', update);
for (const button of document.querySelectorAll('.presets button')) {
  button.addEventListener('click', () => {
    speed.value = button.textContent;
    update();
  });
}
update();
