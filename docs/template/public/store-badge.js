const badges = Array.from(document.querySelectorAll('ms-store-badge'));
if (badges.length > 0) {
  const reducedMotionQuery = window.matchMedia('(prefers-reduced-motion: reduce)');

  const resolveTheme = () => {
    const docTheme = document.documentElement.getAttribute('data-bs-theme');
    if (docTheme === 'dark' || docTheme === 'light') {
      return docTheme;
    }
    return window.matchMedia('(prefers-color-scheme: dark)').matches ? 'dark' : 'light';
  };

  const syncBadges = () => {
    const theme = resolveTheme();
    const animation = reducedMotionQuery.matches ? 'off' : 'on';
    for (const badge of badges) {
      badge.setAttribute('theme', theme);
      badge.setAttribute('animation', animation);
    }
  };

  syncBadges();

  const observer = new MutationObserver(syncBadges);
  observer.observe(document.documentElement, {
    attributes: true,
    attributeFilter: ['data-bs-theme']
  });

  if (typeof reducedMotionQuery.addEventListener === 'function') {
    reducedMotionQuery.addEventListener('change', syncBadges);
  }

  if (window.customElements && typeof window.customElements.whenDefined === 'function') {
    window.customElements.whenDefined('ms-store-badge').then(() => {
      syncBadges();
      for (const badge of badges) {
        const wrap = badge.closest('.store-badge-wrap');
        if (wrap) {
          wrap.classList.add('is-upgraded');
        }
      }
    });
  }
}
