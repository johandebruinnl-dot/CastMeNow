(() => {
  const states = new WeakMap();
  const text = {
    en: { heading: 'Room calendar', available: 'Available', busy: 'In use', unknown: 'Availability unknown',
      next: 'Reservations', noEvents: 'No upcoming reservations in this view.', reserved: 'Reserved',
      setup: 'Choose a connected calendar source in the controller.', loading: 'Loading room availability…',
      disconnected: 'Reconnect this calendar in the controller.', error: 'Calendar information is unavailable.',
      expired: 'Waiting for fresh calendar information.', offline: 'The room calendar requires a connected player.',
      allDay: 'All day', until: 'Until', updated: 'Updated', private: 'Private reservation',
      date: 'Room date and time', provider: 'Calendar provider', today: 'Today' },
    nl: { heading: 'Ruimtekalender', available: 'Beschikbaar', busy: 'Bezet', unknown: 'Beschikbaarheid onbekend',
      next: 'Reserveringen', noEvents: 'Geen aankomende reserveringen in dit overzicht.', reserved: 'Gereserveerd',
      setup: 'Kies een verbonden kalenderbron in de controller.', loading: 'Beschikbaarheid ophalen…',
      disconnected: 'Verbind deze kalender opnieuw in de controller.', error: 'Kalenderinformatie is niet beschikbaar.',
      expired: 'Wachten op actuele kalenderinformatie.', offline: 'Voor de ruimtekalender is een verbonden speler nodig.',
      allDay: 'Hele dag', until: 'Tot', updated: 'Bijgewerkt', private: 'Privéreservering',
      date: 'Datum en tijd van de ruimte', provider: 'Kalenderprovider', today: 'Vandaag' },
  };

  function node(tag, className, value) {
    const element = document.createElement(tag);
    element.className = className;
    if (value != null) element.textContent = value;
    return element;
  }

  function create(options = {}) {
    const element = node('section', 'calendar-slide');
    element.innerHTML = '<div class="rc-content"><header class="rc-header"><img class="rc-logo" src="/assets/brand/cast-dark.png" alt="Cast.meNOW!"><div class="rc-clock"><p data-rc="date"></p><strong data-rc="clock"></strong><span data-rc="zone"></span></div></header>'
      + '<p class="rc-label" data-rc="heading"></p><h1 class="rc-room" data-rc="room"></h1>'
      + '<div class="rc-main"><section class="rc-availability" aria-live="polite"><p class="rc-status" data-rc="availability"></p><h2 class="rc-current" data-rc="current"></h2><p class="rc-until" data-rc="until"></p><p class="rc-notice" data-rc="notice" role="status"></p></section>'
      + '<section class="rc-agenda"><h2 data-rc="next"></h2><ol data-rc="events"></ol><p class="rc-empty" data-rc="empty"></p></section></div>'
      + '<footer class="rc-footer"><p data-rc="provider"></p><p data-rc="updated"></p></footer></div>';
    states.set(element, { nodes: Object.fromEntries([...element.querySelectorAll('[data-rc]')].map(entry => [entry.dataset.rc, entry])), options: {}, snapshot: undefined });
    const { snapshot, ...settings } = options;
    update(element, snapshot, settings);
    return element;
  }

  function update(element, snapshot, options = {}) {
    const state = states.get(element);
    if (!state) return;
    state.snapshot = snapshot;
    state.options = { ...state.options, ...options };
    render(element, state);
  }

  function render(element, state) {
    const copy = text[state.options.language === 'nl' ? 'nl' : 'en'];
    const locale = state.options.language === 'nl' ? 'nl-NL' : 'en-GB';
    const now = Number.isFinite(state.options.now) ? state.options.now : Date.now();
    const snapshot = state.options.offline ? null : state.snapshot;
    const nodes = state.nodes;
    let timeZone = snapshot?.timeZone || 'UTC';
    try { new Intl.DateTimeFormat(locale, { timeZone }).format(now); }
    catch { timeZone = 'UTC'; }
    const time = new Intl.DateTimeFormat(locale, { hour: '2-digit', minute: '2-digit', timeZone });
    const date = new Intl.DateTimeFormat(locale, { weekday: 'long', day: 'numeric', month: 'long', timeZone });
    const shortDate = new Intl.DateTimeFormat(locale, { weekday: 'short', day: 'numeric', month: 'short', timeZone });
    const dayKey = value => new Intl.DateTimeFormat('sv-SE', { year: 'numeric', month: '2-digit', day: '2-digit', timeZone }).format(value);
    const validEvents = Array.isArray(snapshot?.events) && snapshot.events.every(event => {
      const start = Date.parse(event?.start), end = Date.parse(event?.end);
      return Number.isFinite(start) && Number.isFinite(end) && end > start;
    });
    const fresh = !state.options.offline && snapshot?.status === 'ready' && validEvents && Date.parse(snapshot.expiresAt) > now;
    const events = fresh && Array.isArray(snapshot.events) ? snapshot.events.flatMap(event => {
      const start = Date.parse(event?.start), end = Date.parse(event?.end);
      return Number.isFinite(start) && Number.isFinite(end) && end > start && end > now
        ? [{ ...event, startMs: start, endMs: end }] : [];
    }).sort((a, b) => a.startMs - b.startMs || a.endMs - b.endMs) : [];
    const current = events.filter(event => event.busy !== false && event.startMs <= now && now < event.endMs);
    const known = fresh && ['available', 'busy'].includes(snapshot.availability);
    const availability = known ? current.length ? 'busy' : 'available' : 'unknown';
    element.lang = state.options.language === 'nl' ? 'nl' : 'en';
    element.dataset.availability = availability;
    element.setAttribute('aria-label', copy.heading);
    nodes.heading.textContent = copy.heading;
    nodes.room.textContent = snapshot?.roomName || copy.heading;
    nodes.date.textContent = date.format(now);
    nodes.clock.textContent = time.format(now);
    nodes.clock.setAttribute('aria-label', copy.date);
    nodes.zone.textContent = snapshot?.timeZone ? timeZone : '';
    nodes.availability.textContent = copy[availability];
    nodes.current.textContent = current.length ? current[0].isPrivate ? copy.reserved : current[0].title || copy.reserved : '';
    let until = current.length ? Math.max(...current.map(event => event.endMs))
      : events.find(event => event.busy !== false && event.startMs > now)?.startMs;
    if (current.length) {
      for (const event of events) {
        if (event.busy !== false && event.startMs <= until && event.endMs > until) until = event.endMs;
      }
    }
    nodes.until.textContent = known && Number.isFinite(until) ? copy.until + ' '
      + (dayKey(until) === dayKey(now) ? '' : shortDate.format(until) + ' ') + time.format(until) : '';
    const notice = state.options.offline ? copy.offline : snapshot === undefined ? copy.loading
      : !snapshot || snapshot.status === 'setup' ? copy.setup : snapshot.status === 'disconnected' ? copy.disconnected
        : snapshot.status === 'ready' && !validEvents ? copy.error : snapshot.status === 'ready' && !fresh ? copy.expired
          : snapshot.status !== 'ready' ? copy.error : '';
    nodes.notice.textContent = notice;
    nodes.notice.hidden = !notice;
    nodes.next.textContent = copy.next;
    nodes.events.replaceChildren();
    for (const event of events.slice(0, 5)) {
      const item = node('li', 'rc-event');
      const when = node('p', 'rc-event-time');
      const day = dayKey(event.startMs) === dayKey(now) ? copy.today : shortDate.format(event.startMs);
      when.textContent = day + ' · ' + (event.allDay ? copy.allDay : time.format(event.startMs) + '–' + time.format(event.endMs));
      item.append(when, node('h3', 'rc-event-title', event.isPrivate ? copy.reserved : event.title || copy.reserved));
      if (event.isPrivate) item.setAttribute('aria-label', copy.private + ', ' + when.textContent);
      nodes.events.append(item);
    }
    nodes.empty.textContent = fresh && !events.length ? copy.noEvents : '';
    nodes.empty.hidden = !nodes.empty.textContent;
    const provider = snapshot?.provider === 'microsoft365' || snapshot?.provider === 'microsoft' ? 'Microsoft 365'
      : snapshot?.provider === 'google' ? 'Google Calendar' : '';
    nodes.provider.textContent = provider;
    nodes.provider.setAttribute('aria-label', copy.provider);
    const fetchedAt = Date.parse(snapshot?.fetchedAt);
    nodes.updated.textContent = fresh && Number.isFinite(fetchedAt) ? copy.updated + ' ' + time.format(fetchedAt) : '';
  }

  window.calendarSlide = { create, update };
})();
