function tick() {
  document.getElementById("clock").textContent =
    new Date().toLocaleString("ru-RU", { weekday: "long", day: "numeric", month: "long", hour: "2-digit", minute: "2-digit" });
}
tick();
setInterval(tick, 10000);
