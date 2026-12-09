// Telefonda servis formu: fotoğrafları yüklemeden önce küçültür, müşteri imzasını ekrandan alır.
(() => {
  const form = document.querySelector('[data-visit-form]');
  if (!form) return;
  const save = form.querySelector('[data-visit-save]');
  const MAX_EDGE = 1600;

  // ---- Fotoğraflar ----
  const canTransfer = (() => { try { return !!new DataTransfer(); } catch { return false; } })();
  const stores = {};
  form.querySelectorAll('[data-photo-store]').forEach(input => { stores[input.dataset.photoStore] = { input, files: [] }; });

  // Aynı anda iki seçim yapılabilir; düğme son hazırlık bitince açılır.
  const saveLabel = save.textContent;
  let pending = 0;
  function busy(delta) {
    pending += delta;
    save.disabled = pending > 0;
    save.textContent = pending > 0 ? 'Fotoğraflar hazırlanıyor…' : saveLabel;
  }

  async function shrink(file) {
    try {
      const bitmap = await createImageBitmap(file, { imageOrientation: 'from-image' });
      const scale = Math.min(1, MAX_EDGE / Math.max(bitmap.width, bitmap.height));
      const canvas = document.createElement('canvas');
      canvas.width = Math.round(bitmap.width * scale);
      canvas.height = Math.round(bitmap.height * scale);
      canvas.getContext('2d').drawImage(bitmap, 0, 0, canvas.width, canvas.height);
      bitmap.close?.();
      const blob = await new Promise(resolve => canvas.toBlob(resolve, 'image/jpeg', 0.85));
      if (!blob || blob.size >= file.size) return file;
      return new File([blob], file.name.replace(/\.[^.]+$/, '') + '.jpg', { type: 'image/jpeg' });
    } catch {
      return file; // tarayıcı okuyamazsa (ör. HEIC) asıl dosya gönderilir, sunucu karar verir
    }
  }

  function render(name) {
    const store = stores[name];
    const transfer = new DataTransfer();
    store.files.forEach(f => transfer.items.add(f));
    store.input.files = transfer.files;
    const preview = form.querySelector(`[data-photo-preview="${name}"]`);
    preview.replaceChildren(...store.files.map((file, i) => {
      const item = document.createElement('div');
      item.className = 'sv-photo';
      const img = document.createElement('img');
      img.src = URL.createObjectURL(file);
      img.alt = file.name;
      img.onload = () => URL.revokeObjectURL(img.src);
      const remove = document.createElement('button');
      remove.type = 'button';
      remove.className = 'admin-btn admin-btn--secondary';
      remove.textContent = 'Çıkar';
      remove.addEventListener('click', () => { store.files.splice(i, 1); render(name); });
      item.append(img, remove);
      return item;
    }));
  }

  form.querySelectorAll('[data-photo-input]').forEach(picker => {
    const name = picker.dataset.photoInput;
    if (!canTransfer) { picker.name = name; return; } // eski tarayıcı: seçilen dosyalar olduğu gibi gider
    picker.addEventListener('change', async () => {
      const files = [...picker.files];
      picker.value = '';
      if (!files.length) return;
      busy(1);
      try {
        for (const file of files) stores[name].files.push(await shrink(file));
        render(name);
      } finally {
        busy(-1);
      }
    });
  });

  // ---- İmza ----
  const canvas = form.querySelector('[data-signature-pad]');
  const value = form.querySelector('[data-signature-value]');
  if (!canvas || !value) return;
  const ctx = canvas.getContext('2d');
  let drawn = false, drawing = false, last = null;

  function size() {
    const rect = canvas.getBoundingClientRect();
    const ratio = Math.min(window.devicePixelRatio || 1, 2400 / Math.max(rect.width, 1));
    const previous = drawn ? canvas.toDataURL('image/png') : null;
    canvas.width = Math.round(rect.width * ratio);
    canvas.height = Math.round(rect.height * ratio);
    ctx.setTransform(ratio, 0, 0, ratio, 0, 0);
    ctx.lineWidth = 2.2;
    ctx.lineCap = ctx.lineJoin = 'round';
    ctx.strokeStyle = '#111827';
    if (previous) restore(previous);
  }

  function restore(url) {
    const img = new Image();
    img.onload = () => { const r = canvas.getBoundingClientRect(); ctx.drawImage(img, 0, 0, r.width, r.height); drawn = true; };
    img.src = url;
  }

  function point(e) { const r = canvas.getBoundingClientRect(); return { x: e.clientX - r.left, y: e.clientY - r.top }; }

  canvas.addEventListener('pointerdown', e => {
    e.preventDefault();
    canvas.setPointerCapture(e.pointerId);
    drawing = true;
    last = point(e);
    ctx.beginPath();
    ctx.arc(last.x, last.y, ctx.lineWidth / 2, 0, Math.PI * 2);
    ctx.fillStyle = ctx.strokeStyle;
    ctx.fill();
    drawn = true;
  });
  canvas.addEventListener('pointermove', e => {
    if (!drawing) return;
    e.preventDefault();
    const p = point(e);
    ctx.beginPath();
    ctx.moveTo(last.x, last.y);
    ctx.lineTo(p.x, p.y);
    ctx.stroke();
    last = p;
  });
  const stop = () => { drawing = false; };
  canvas.addEventListener('pointerup', stop);
  canvas.addEventListener('pointercancel', stop);

  form.querySelector('[data-signature-clear]')?.addEventListener('click', () => {
    ctx.save(); ctx.setTransform(1, 0, 0, 1, 0, 0); ctx.clearRect(0, 0, canvas.width, canvas.height); ctx.restore();
    drawn = false;
    value.value = '';
  });

  form.addEventListener('submit', () => { value.value = drawn ? canvas.toDataURL('image/png') : ''; });

  size();
  if (value.value) restore(value.value); // doğrulama hatasından dönünce imza kaybolmasın
  let width = canvas.getBoundingClientRect().width;
  window.addEventListener('resize', () => { const w = canvas.getBoundingClientRect().width; if (w !== width) { width = w; size(); } });
})();
