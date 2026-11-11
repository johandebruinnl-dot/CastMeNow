(() => {
  const labels = {
    en: { locale: 'en-GB', event: 'Event', employee: 'New employee' },
    nl: { locale: 'nl-NL', event: 'Evenement', employee: 'Nieuwe collega' },
  };

  function element(tag, className, value, color) {
    const node = document.createElement(tag);
    node.className = className;
    if (value) node.textContent = value;
    if (color) node.style.color = color;
    return node;
  }

  function image(className, url, alt = '') {
    const node = element('img', className);
    node.src = url;
    node.alt = alt;
    return node;
  }

  function create(item, { templateId, backgroundUrl, language } = {}) {
    const copy = labels[language] || labels.en;
    const brand = { eltra: 'Eltra', vanwees: 'Van Wees' }[templateId];
    const root = element('section', `announcement-template extra-slide extra-slide-${item.kind}`);
    root.style.setProperty('--extra-slide-message-scale', Math.min(175, Math.max(90, item.messageScale ?? 100)) / 100);
    if (brand) root.dataset.template = templateId;

    const isEvent = item.kind === 'event';
    const eventImage = isEvent && (backgroundUrl || (brand && `/player/brands/${templateId}-hero.jpg`));
    if (eventImage) root.append(image('announcement-template-image extra-slide-background', eventImage));
    if (brand) root.append(image('announcement-template-logo', `/player/brands/${templateId}.svg`, brand));

    const content = element('div', 'extra-slide-content');
    content.append(element('p', 'extra-slide-label', copy[item.kind]), element('h1', 'extra-slide-title', item.title, item.titleColor));
    if (isEvent) {
      const details = element('div', 'event-details', null, item.eventDetailsColor);
      const date = new Date(`${item.eventDate}T00:00:00Z`);
      if (Number.isFinite(date.getTime())) {
        const formatted = new Intl.DateTimeFormat(copy.locale, { dateStyle: 'long', timeZone: 'UTC' }).format(date);
        const time = element('time', 'event-date', [formatted, item.eventTime].filter(Boolean).join(' · '));
        time.dateTime = [item.eventDate, item.eventTime].filter(Boolean).join('T');
        details.append(time);
      }
      if (item.eventLocation) details.append(element('p', 'event-location', item.eventLocation));
      content.append(details, element('p', 'event-description', item.message, item.messageColor));
    } else {
      const panel = element('div', 'employee-panel');
      panel.dataset.photoSide = item.employeePhotoSide || 'left';
      const portrait = element('div', 'employee-portrait');
      portrait.dataset.photoPosition = item.employeePhotoPosition || 'center';
      const initials = (item.title || '').trim().split(/\s+/).slice(0, 2).map(part => Array.from(part)[0]).join('');
      portrait.append(backgroundUrl ? image('employee-photo', backgroundUrl) : element('span', 'employee-initials', initials));
      const story = element('div', 'employee-story');
      story.append(element('p', 'employee-story-text', item.message, item.messageColor));
      panel.append(portrait, story);
      content.append(panel);
      root.toggleAttribute('data-scroll-story', item.employeeScroll !== false);
    }
    root.append(content);
    return root;
  }

  function startStoryScroll(root) {
    const viewport = root.querySelector('.employee-story');
    if (!viewport) return 0;
    const story = viewport.firstElementChild;
    for (const animation of story.getAnimations?.() || []) animation.cancel();
    viewport.scrollTop = 0;
    if (!root.hasAttribute('data-scroll-story') || !story.animate || window.matchMedia('(prefers-reduced-motion: reduce)').matches) return 0;

    const distance = viewport.scrollHeight - viewport.clientHeight;
    if (!viewport.clientHeight || distance <= 1) return 0;
    const hold = 1500;
    const pixelsPerSecond = Math.max(18, viewport.clientHeight * 0.15);
    const duration = distance / pixelsPerSecond * 1000 + 2 * hold;
    const bottom = `translateY(-${distance}px)`;
    story.animate([
      { transform: 'none', offset: 0 },
      { transform: 'none', offset: hold / duration },
      { transform: bottom, offset: 1 - hold / duration },
      { transform: bottom, offset: 1 },
    ], { duration, fill: 'forwards' });
    return duration / 1000;
  }

  window.extraSlides = { create, startStoryScroll };
})();
