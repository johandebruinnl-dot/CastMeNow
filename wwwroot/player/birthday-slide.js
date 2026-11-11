(() => {
  const birthdayCopy = {
    en: { locale: 'en-GB', label: 'Birthdays', today: 'Today', empty: 'No birthdays this month.', title: month => 'Birthdays in ' + month },
    nl: { locale: 'nl-NL', label: 'Verjaardagen', today: 'Vandaag', empty: 'Geen verjaardagen deze maand.', title: month => 'Verjaardagen in ' + month },
  };
  const defaultAccent = '#dc4405';

  function dateKey(date = new Date()) {
    return String(date.getMonth() + 1).padStart(2, '0') + '-' + String(date.getDate()).padStart(2, '0');
  }

  function text(tag, className, value, color) {
    const element = document.createElement(tag);
    element.className = className;
    element.textContent = value;
    if (color) element.style.color = color;
    return element;
  }

  function image(className, url, alt = '') {
    const element = document.createElement('img');
    element.className = className;
    element.src = url;
    element.alt = alt;
    return element;
  }

  function accentForeground(accent) {
    const channels = accent.slice(1).match(/../g).map(value => parseInt(value, 16) / 255);
    const [red, green, blue] = channels.map(value => value <= 0.04045 ? value / 12.92 : ((value + 0.055) / 1.055) ** 2.4);
    return 0.2126 * red + 0.7152 * green + 0.0722 * blue > 0.179 ? '#101820' : '#fff';
  }

  function confetti() {
    const layer = document.createElement('div');
    layer.className = 'birthday-confetti';
    layer.setAttribute('aria-hidden', 'true');
    const edges = [
      (along, depth) => [along, depth],
      (along, depth) => [100 - depth, along],
      (along, depth) => [along, 100 - depth],
      (along, depth) => [depth, along],
    ];
    for (const [edge, point] of edges.entries()) {
      for (let lane = 0; lane < 12; lane++) {
        const piece = document.createElement('i');
        const index = lane * edges.length + edge;
        const along = 5 + (lane * 37 + edge * 13) % 90;
        const [startX, startY] = point(along, -5);
        const [peakX, peakY] = point(30 + (along * 0.4), 22 + (index * 19) % 41);
        const drift = (index * 7) % 27 - 13;
        piece.style.setProperty('--confetti-start-x', `${startX}%`);
        piece.style.setProperty('--confetti-start-y', `${startY}%`);
        piece.style.setProperty('--confetti-peak-x', `${peakX}%`);
        piece.style.setProperty('--confetti-peak-y', `${peakY}%`);
        piece.style.setProperty('--confetti-end-x', `${peakX + drift}%`);
        piece.style.setProperty('--confetti-end-y', `${peakY + 32 + (index % 19)}%`);
        piece.style.setProperty('--confetti-delay', `${(index * 43) % 520}ms`);
        piece.style.setProperty('--confetti-spin', `${(lane % 2 ? 1 : -1) * (250 + index * 13)}deg`);
        layer.append(piece);
      }
    }
    for (const [index, x] of [8, 18, 78, 89].entries()) {
      const balloon = document.createElement('span');
      balloon.className = 'birthday-balloon';
      balloon.style.setProperty('--balloon-x', `${x}%`);
      balloon.style.setProperty('--balloon-delay', `${160 + index * 230}ms`);
      layer.append(balloon);
    }
    return layer;
  }

  function create(item, { templateId, backgroundUrl, language, celebrate = false, now = new Date() } = {}) {
    const copy = language === 'nl' ? birthdayCopy.nl : birthdayCopy.en;
    const today = dateKey(now);
    const entries = (item.birthdays || [])
      .filter(entry => entry?.name?.trim() && /^\d{2}-\d{2}$/.test(entry.date) && entry.date.slice(0, 2) === today.slice(0, 2))
      .sort((first, second) => first.date.localeCompare(second.date) || first.name.localeCompare(second.name, copy.locale));
    const accent = /^#[0-9a-f]{6}$/i.test(item.birthdayHighlightColor) ? item.birthdayHighlightColor : defaultAccent;
    const brand = templateId === 'eltra' ? 'Eltra' : templateId === 'vanwees' ? 'Van Wees' : null;
    const root = document.createElement('section');
    root.className = 'announcement-template birthday-slide';
    root.style.setProperty('--birthday-accent', accent);
    root.style.setProperty('--birthday-accent-foreground', accentForeground(accent));
    root.style.setProperty('--birthday-text-scale', (item.birthdayTextScale || 100) / 100);
    root.toggleAttribute('data-birthday-centered', item.birthdayCentered === true);
    if (brand) root.dataset.template = templateId;

    const imageUrl = backgroundUrl || (brand ? '/player/brands/' + templateId + '-hero.jpg' : null);
    if (imageUrl) root.append(image('announcement-template-image birthday-background', imageUrl));

    const content = document.createElement('div');
    content.className = 'birthday-content';
    const month = new Intl.DateTimeFormat(copy.locale, { month: 'long' }).format(now);
    const title = text('h1', 'birthday-title', item.title?.trim() || copy.title(month), item.titleColor);
    content.append(text('p', 'birthday-label', copy.label), title);

    if (entries.length) {
      const list = document.createElement('ul');
      list.className = 'birthday-list';
      list.classList.toggle('birthday-list-dense', entries.length > 12);
      list.classList.toggle('birthday-list-single', entries.length <= 5);
      const dateFormat = new Intl.DateTimeFormat(copy.locale, { day: 'numeric', month: 'short', timeZone: 'UTC' });
      for (const entry of entries) {
        const row = document.createElement('li');
        const [entryMonth, entryDay] = entry.date.split('-').map(Number);
        const date = dateFormat.format(new Date(Date.UTC(2000, entryMonth - 1, entryDay)));
        row.classList.toggle('birthday-today', entry.date === today);
        row.append(text('strong', 'birthday-name', entry.name, item.birthdayNameColor),
          text('span', 'birthday-date', date, item.birthdayNameColor));
        if (entry.date === today) row.append(text('span', 'birthday-today-label', copy.today));
        list.append(row);
      }
      content.append(list);
    } else {
      content.append(text('p', 'birthday-empty', copy.empty));
    }
    root.append(content);
    if (brand) root.append(image('announcement-template-logo', '/player/brands/' + templateId + '.svg', brand));
    if (celebrate && entries.some(entry => entry.date === today)) root.append(confetti());
    return root;
  }

  function applyAnnouncementLayout(root, item) {
    const position = /^(top|middle|bottom)-(left|center|right)$/.exec(item.titlePosition || '');
    if (position) {
      const [, vertical, horizontal] = position;
      root.dataset.titlePosition = item.titlePosition;
      root.style.setProperty('--announcement-vertical', { top: 'flex-start', middle: 'center', bottom: 'flex-end' }[vertical]);
      root.style.setProperty('--announcement-horizontal', { left: 'flex-start', center: 'center', right: 'flex-end' }[horizontal]);
      root.style.setProperty('--announcement-text-align', horizontal);
    } else {
      delete root.dataset.titlePosition;
    }
    root.style.setProperty('--announcement-title-scale', (item.titleScale || 100) / 100);
    root.style.setProperty('--announcement-message-scale', (item.messageScale || 100) / 100);
    root.toggleAttribute('data-large-title', item.titleScale > 115);
  }

  window.birthdaySlides = { create, dateKey };
  window.announcementLayout = { apply: applyAnnouncementLayout };
})();
