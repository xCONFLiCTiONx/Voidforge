// Voidforge Website — Navigation & Accessible Lightbox Dialog

document.addEventListener('DOMContentLoaded', () => {
  // Mobile Navigation Toggle
  const menuToggle = document.getElementById('menuToggle');
  const navLinks = document.getElementById('navLinks');
  if (menuToggle && navLinks) {
    menuToggle.addEventListener('click', () => {
      const expanded = navLinks.classList.toggle('open');
      menuToggle.setAttribute('aria-expanded', String(expanded));
    });
  }

  // Accessible Lightbox Dialog (Modern Web Guidance: closedby="any" + Safari fallback)
  const dialog = document.getElementById('lightboxDialog');
  if (!dialog) return;

  const imgEl = document.getElementById('lightboxImg');
  const titleEl = document.getElementById('lightboxTitle');
  const captionEl = document.getElementById('lightboxCaption');

  document.querySelectorAll('[data-lightbox-src]').forEach((trigger) => {
    trigger.addEventListener('click', () => {
      imgEl.src = trigger.dataset.lightboxSrc;
      imgEl.alt = trigger.dataset.lightboxTitle || 'Voidforge Screenshot';
      titleEl.textContent = trigger.dataset.lightboxTitle || 'Voidforge';
      captionEl.textContent = trigger.dataset.lightboxCaption || '';
      dialog.showModal();
    });
  });

  // Fallback light-dismiss for browsers without closedby="any" support (e.g. Safari)
  if (!('closedBy' in HTMLDialogElement.prototype)) {
    dialog.addEventListener('click', (event) => {
      if (event.target !== dialog) return;
      const rect = dialog.getBoundingClientRect();
      const inside =
        rect.top <= event.clientY &&
        event.clientY <= rect.top + rect.height &&
        rect.left <= event.clientX &&
        event.clientX <= rect.left + rect.width;
      if (!inside) {
        dialog.close();
      }
    });
  }
});
