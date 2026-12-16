// Bölüm seçerek yazdırma: [data-print-parts] düğmesi basılacak bölümleri sayar (ör. "drawings materials").
// [data-part] işaretli bölüm yalnızca seçilen bölümlerden biriyse basılır; "!drawings" ise çizim seçilmediğinde basılır
// (ör. çizimsiz iş emrindeki poz tablosu). Ekranda her şey görünür, "!" ile başlayanlar ekranda gizlidir.
// Ctrl+P veya tarayıcı menüsüyle yazdırılınca [data-print-default] işaretli düğmenin seçimi geçerlidir.
(() => {
  let chosen = false;
  const apply = (parts) => {
    const set = new Set((parts || "").split(/\s+/).filter(Boolean));
    document.querySelectorAll("[data-part]").forEach((el) => {
      const show = el.dataset.part.split(/\s+/).some((p) => (p.startsWith("!") ? !set.has(p.slice(1)) : set.has(p)));
      el.classList.toggle("print-skip", !show);
    });
  };
  document.addEventListener("click", (event) => {
    const button = event.target.closest("[data-print-parts]");
    if (!button) return;
    event.preventDefault();
    chosen = true;
    apply(button.dataset.printParts);
    const title = document.title;
    if (button.dataset.printTitle) document.title = button.dataset.printTitle; // kaydedilen PDF'in önerilen adı
    addEventListener("afterprint", () => { document.title = title; }, { once: true });
    window.print();
  });
  addEventListener("beforeprint", () => {
    if (chosen) return;
    const fallback = document.querySelector("[data-print-default]");
    if (fallback) apply(fallback.dataset.printParts);
  });
  addEventListener("afterprint", () => {
    chosen = false;
    document.querySelectorAll(".print-skip").forEach((el) => el.classList.remove("print-skip"));
  });
})();
