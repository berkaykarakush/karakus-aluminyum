// İş panosu: kartlar sütunlar arasında ve sütun içinde sürüklenir; yeni sütun ve sıra sunucuya kaydedilir.
// Dokunmatik ekranda sürükleme yerine kartın ◀ ▶ düğmeleri kullanılır (form gönderir, JS gerekmez).
(function () {
  const board = document.querySelector("[data-task-board]");
  if (!board) return;
  const token = board.querySelector("input[name=__RequestVerificationToken]")?.value;
  const status = document.createElement("div");
  status.className = "tb-status";
  status.setAttribute("role", "status");
  document.body.appendChild(status);
  let timer;
  function say(text, error) {
    status.textContent = text;
    status.classList.toggle("is-error", !!error);
    status.classList.add("is-on");
    clearTimeout(timer);
    timer = setTimeout(() => status.classList.remove("is-on"), 3500);
  }
  function counts() {
    board.querySelectorAll("[data-column]").forEach(col => {
      const count = col.querySelector("[data-count]");
      if (count) count.textContent = col.querySelectorAll(".tb-card").length;
    });
  }

  let dragged = null;
  board.addEventListener("dragstart", e => {
    const card = e.target.closest(".tb-card");
    if (!card) return;
    dragged = card;
    card.classList.add("is-dragging");
    e.dataTransfer.effectAllowed = "move";
    e.dataTransfer.setData("text/plain", card.dataset.id);
  });
  board.addEventListener("dragend", () => {
    dragged?.classList.remove("is-dragging");
    board.querySelectorAll(".is-over").forEach(x => x.classList.remove("is-over"));
    dragged = null;
  });

  // Fare imlecinin altındaki karttan sonraki kart: kart onun önüne girer.
  function after(list, y) {
    const cards = [...list.querySelectorAll(".tb-card:not(.is-dragging)")];
    return cards.find(c => { const r = c.getBoundingClientRect(); return y < r.top + r.height / 2; }) || null;
  }

  board.querySelectorAll(".tb-list").forEach(list => {
    list.addEventListener("dragover", e => {
      if (!dragged) return;
      e.preventDefault();
      list.classList.add("is-over");
      const next = after(list, e.clientY);
      if (next) list.insertBefore(dragged, next); else list.appendChild(dragged);
    });
    list.addEventListener("dragleave", e => { if (!list.contains(e.relatedTarget)) list.classList.remove("is-over"); });
    list.addEventListener("drop", async e => {
      e.preventDefault();
      list.classList.remove("is-over");
      const card = dragged || board.querySelector(`.tb-card[data-id="${e.dataTransfer.getData("text/plain")}"]`);
      if (!card) return;
      const column = Number(list.closest("[data-column]").dataset.column); // ProjectTaskStatus sayısı
      // Sıra, önüne bırakıldığı karta göre kaydedilir; filtreli panoda gizli kartların sırası bozulmaz.
      const beforeId = card.nextElementSibling?.classList.contains("tb-card") ? Number(card.nextElementSibling.dataset.id) : null;
      const before = card.dataset.status;
      counts();
      try {
        const response = await fetch("/yonetim/isler/tasi", {
          method: "POST",
          headers: { "Content-Type": "application/json", RequestVerificationToken: token },
          body: JSON.stringify({ id: Number(card.dataset.id), status: column, beforeId })
        });
        const data = await response.json().catch(() => ({}));
        if (!response.ok) throw new Error(data.error || "Kaydedilemedi.");
        card.dataset.status = String(data.status);
        const dates = card.querySelector("[data-dates]");
        if (dates && (data.doneOn || data.startedOn)) dates.textContent = data.doneOn ? "Bitti " + data.doneOn : "Başladı " + data.startedOn;
        if (data.status === 3) card.classList.remove("is-late"); // Bitti
        say(data.message || (before === String(data.status) ? "Sıra kaydedildi." : "Taşındı: " + list.closest("[data-column]").dataset.label + "."));
      } catch (error) {
        say(error.message + " Sayfa yenileniyor…", true);
        setTimeout(() => location.reload(), 1500);
      }
    });
  });
})();
