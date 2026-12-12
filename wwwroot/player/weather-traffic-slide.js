(() => {
  const states = new WeakMap();
  const labels = {
    en: {
      locale: 'en-GB', heading: 'Weather and traffic', location: 'Player location',
      weather: 'Local weather', traffic: 'Traffic nearby', current: 'Current conditions',
      today: 'Today', tomorrow: 'Tomorrow', lowHigh: 'Low / high', low: 'Low', high: 'High',
      rain: 'Precipitation', wind: 'Wind', loading: 'Getting local information…',
      setup: 'Set this player’s country and postal code in the controller.',
      weatherUnavailable: 'Weather information is unavailable.',
      trafficUnavailable: 'Traffic information is unavailable.',
      offline: 'Live weather and traffic require a connected player.',
      noIncidents: 'No reported traffic incidents.', oneIncident: 'reported incident',
      incidents: 'reported incidents', more: 'more', kilometer: 'near km',
      delay: 'min delay', updated: 'Updated', forecast: 'Choose a forecast day',
      conditionUnavailable: 'Condition unavailable', metNorway: 'Forecast adapted from MET Norway',
    },
    nl: {
      locale: 'nl-NL', heading: 'Weer en verkeer', location: 'Locatie van de speler',
      weather: 'Lokaal weer', traffic: 'Verkeer in de buurt', current: 'Actuele omstandigheden',
      today: 'Vandaag', tomorrow: 'Morgen', lowHigh: 'Minimum / maximum', low: 'Min.', high: 'Max.',
      rain: 'Neerslag', wind: 'Wind', loading: 'Lokale informatie ophalen…',
      setup: 'Stel het land en de postcode van deze speler in via de controller.',
      weatherUnavailable: 'Weerinformatie is niet beschikbaar.',
      trafficUnavailable: 'Verkeersinformatie is niet beschikbaar.',
      offline: 'Voor actueel weer en verkeer is een verbonden speler nodig.',
      noIncidents: 'Geen gemelde verkeersincidenten.', oneIncident: 'gemeld incident',
      incidents: 'gemelde incidenten', more: 'meer', kilometer: 'bij km',
      delay: 'min vertraging', updated: 'Bijgewerkt', forecast: 'Kies een dag voor de verwachting',
      conditionUnavailable: 'Onbekend', metNorway: 'Verwachting gebaseerd op MET Norway',
    },
  };
  const dutchConditions = {
    Clear: 'Helder', 'Mostly clear': 'Vrij helder', 'Partly cloudy': 'Deels bewolkt',
    Cloudy: 'Bewolkt', Rain: 'Regen', Sleet: 'Natte sneeuw', Snow: 'Sneeuw',
    Thunderstorms: 'Onweer', Fog: 'Mist',
  };
  const sun = 'M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19M5 19l1.5-1.5m11-11L19 5 M16 12a4 4 0 1 1-8 0 4 4 0 0 1 8 0Z';
  const cloud = 'M6 15h12a3.5 3.5 0 0 0 .3-7A5 5 0 0 0 9 7a4 4 0 0 0-3 8Z';
  const icons = {
    Clear: sun, 'Mostly clear': sun,
    'Partly cloudy': 'M8 2v2M2 8h2M3.5 3.5 5 5m6 0 1.5-1.5M5 11a4.3 4.3 0 0 1 7-5 M7.5 19h11a3.5 3.5 0 1 0 .3-7A4.7 4.7 0 0 0 10 11a4.3 4.3 0 0 0-2.5 8Z',
    Cloudy: cloud, Rain: cloud + ' M8 18l-1 3m6-3-1 3m6-3-1 3',
    Sleet: cloud + ' M8 18l-1 3m6-3v3m5-3-1 3',
    Snow: cloud + ' M8 18v3m-1.5-1.5h3M16 18v3m-1.5-1.5h3',
    Thunderstorms: cloud + ' M13 16l-3 3h3l-2 3',
    Fog: cloud + ' M4 18h16m-13 3h10',
  };

  function node(tag, className, text) {
    const element = document.createElement(tag);
    element.className = className;
    if (text != null) element.textContent = text;
    return element;
  }

  function icon(condition) {
    if (!Object.hasOwn(icons, condition)) return null;
    const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
    svg.setAttribute('viewBox', '0 0 24 24');
    svg.setAttribute('aria-hidden', 'true');
    svg.setAttribute('focusable', 'false');
    const path = document.createElementNS(svg.namespaceURI, 'path');
    path.setAttribute('d', icons[condition]);
    svg.append(path);
    return svg;
  }

  function create(options = {}) {
    const element = node('section', 'weather-traffic-slide');
    element.innerHTML = [
      '<div class="wt-content">',
      '<header class="wt-header"><img class="wt-logo" src="/assets/brand/cast-dark.png" alt="Cast.meNOW!">',
      '<div class="wt-location"><span data-wt="location-label"></span><strong data-wt="place"></strong></div></header>',
      '<h1 class="wt-title" data-wt="heading"></h1>',
      '<div class="wt-main"><section class="wt-weather" aria-live="polite">',
      '<div class="wt-weather-top"><p data-wt="day"></p><span class="wt-icon" data-wt="icon"></span></div>',
      '<div class="wt-reading"><p class="wt-temperature" data-wt="temperature"></p>',
      '<p class="wt-range-label" data-wt="range-label" hidden></p><p class="wt-condition" data-wt="condition"></p></div>',
      '<p class="wt-weather-status" data-wt="weather-status" role="status" hidden></p>',
      '<div class="wt-details" data-wt="details"></div></section>',
      '<section class="wt-traffic" aria-live="polite"><h2 data-wt="traffic-heading"></h2>',
      '<p class="wt-traffic-summary" data-wt="traffic-summary"></p><ul class="wt-incidents" data-wt="incidents"></ul>',
      '<p class="wt-traffic-status" data-wt="traffic-status" role="status" hidden></p></section></div>',
      '<div class="wt-forecast" data-wt="forecast" role="group" hidden></div>',
      '<footer class="wt-sources"><p data-wt="weather-source"></p><p data-wt="traffic-source"></p></footer>',
      '<p class="wt-notice" data-wt="notice" hidden></p></div>',
    ].join('');
    const nodes = Object.fromEntries([...element.querySelectorAll('[data-wt]')].map(entry => [entry.dataset.wt, entry]));
    states.set(element, { nodes, selectedDate: null, options: {}, snapshot: undefined });
    nodes.forecast.addEventListener('click', event => {
      const button = event.target.closest('button[data-date]');
      if (!button || !nodes.forecast.contains(button)) return;
      const state = states.get(element);
      state.selectedDate = button.dataset.date;
      render(element, state);
    });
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

  function fresh(feed, now) {
    return feed && Date.parse(feed.expiresAt) > now ? feed : null;
  }

  function forecastDays(weather, today) {
    if (!Array.isArray(weather?.forecast)) return [];
    return weather.forecast.filter(day => {
      if (!day || !/^\d{4}-\d{2}-\d{2}$/.test(day.date) || day.date < today
        || !Number.isFinite(day.lowC) || !Number.isFinite(day.highC)) return false;
      const date = new Date(day.date + 'T00:00:00Z');
      return Number.isFinite(date.getTime()) && date.toISOString().slice(0, 10) === day.date;
    }).slice(0, 3);
  }

  function status(state, copy, unavailable) {
    if (state.options.offline) return unavailable;
    if (state.snapshot === undefined) return copy.loading;
    if (state.snapshot && !state.snapshot.placeName) return copy.setup;
    return unavailable;
  }

  function condition(conditionName, language, copy) {
    return language === 'nl' ? dutchConditions[conditionName] || conditionName || copy.conditionUnavailable
      : conditionName || copy.conditionUnavailable;
  }

  function source(feed, copy, time) {
    if (!feed) return '';
    const attribution = feed.source === labels.en.metNorway ? copy.metNorway : feed.source;
    const timestamp = Date.parse(feed.fetchedAt || feed.validAt);
    return [attribution, Number.isFinite(timestamp) ? copy.updated + ' ' + time.format(timestamp) : ''].filter(Boolean).join(' · ');
  }

  function render(element, state) {
    const language = state.options.language === 'nl' ? 'nl' : 'en';
    const copy = labels[language];
    const now = Number.isFinite(state.options.now) ? state.options.now : Date.now();
    const today = new Intl.DateTimeFormat('sv-SE', { timeZone: 'Europe/Amsterdam', year: 'numeric', month: '2-digit', day: '2-digit' }).format(now);
    const tomorrow = new Date(today + 'T00:00:00Z');
    tomorrow.setUTCDate(tomorrow.getUTCDate() + 1);
    const tomorrowDate = tomorrow.toISOString().slice(0, 10);
    const dateFormat = new Intl.DateTimeFormat(copy.locale, { weekday: 'short', day: 'numeric', month: 'short', timeZone: 'UTC' });
    const time = new Intl.DateTimeFormat(copy.locale, { hour: '2-digit', minute: '2-digit', timeZone: 'Europe/Amsterdam' });
    const number = new Intl.NumberFormat(copy.locale, { maximumFractionDigits: 1, useGrouping: false });
    const weather = state.options.offline ? null : fresh(state.snapshot?.weather, now);
    const traffic = state.options.offline ? null : fresh(state.snapshot?.traffic, now);
    const days = forecastDays(weather, today);
    if (!days.some(day => day.date === state.selectedDate)) state.selectedDate = null;
    const selectedDay = days.find(day => day.date === state.selectedDate);
    const forecastSelected = selectedDay && selectedDay.date !== today;
    const selectedCondition = forecastSelected ? selectedDay.condition : weather?.condition;
    const dayLabel = date => date === today ? copy.today : date === tomorrowDate ? copy.tomorrow : dateFormat.format(new Date(date + 'T00:00:00Z'));
    const nodes = state.nodes;
    element.lang = language;
    element.setAttribute('aria-label', copy.heading);
    nodes.heading.textContent = copy.heading;
    nodes['location-label'].textContent = copy.location;
    nodes.place.textContent = state.snapshot?.placeName || '—';
    nodes.day.textContent = weather ? forecastSelected ? dayLabel(selectedDay.date) : copy.current : copy.weather;
    nodes.icon.replaceChildren();
    const weatherIcon = weather && icon(selectedCondition);
    if (weatherIcon) nodes.icon.append(weatherIcon);
    nodes.temperature.textContent = weather
      ? forecastSelected ? Math.round(selectedDay.lowC) + '° / ' + Math.round(selectedDay.highC) + '°'
        : Number.isFinite(weather.temperatureC) ? number.format(Math.trunc(weather.temperatureC) || 0) + ' °C' : ''
      : '';
    nodes['range-label'].hidden = !forecastSelected;
    nodes['range-label'].textContent = copy.lowHigh + ' · °C';
    nodes.condition.textContent = weather ? condition(selectedCondition, language, copy) : '';
    nodes['weather-status'].hidden = Boolean(weather);
    nodes['weather-status'].textContent = status(state, copy, copy.weatherUnavailable);
    nodes.details.replaceChildren();
    if (weather && !forecastSelected) {
      if (Number.isFinite(weather.precipitationMm)) nodes.details.append(node('span', '', copy.rain + ' ' + number.format(weather.precipitationMm) + ' mm'));
      if (Number.isFinite(weather.windKph)) nodes.details.append(node('span', '', copy.wind + ' ' + number.format(weather.windKph) + ' km/h'));
    }
    if (weather && selectedDay && !forecastSelected) {
      nodes.details.append(node('span', '', copy.low + ' ' + Math.round(selectedDay.lowC) + '° · ' + copy.high + ' ' + Math.round(selectedDay.highC) + '°'));
    }

    nodes['traffic-heading'].textContent = copy.traffic;
    nodes['traffic-status'].hidden = Boolean(traffic);
    nodes['traffic-status'].textContent = status(state, copy, copy.trafficUnavailable);
    const incidents = Array.isArray(traffic?.incidents) ? traffic.incidents : [];
    nodes['traffic-summary'].textContent = !traffic ? '' : incidents.length === 0 ? copy.noIncidents
      : incidents.length + ' ' + (incidents.length === 1 ? copy.oneIncident : copy.incidents);
    nodes.incidents.replaceChildren();
    for (const incident of incidents.slice(0, 2)) {
      const entry = node('li', 'wt-incident');
      const heading = node('div', 'wt-incident-heading');
      const road = incident.road || incident.category;
      if (road) heading.append(node('strong', 'wt-road', road));
      if (Number.isFinite(incident.delayMinutes) && incident.delayMinutes > 0) heading.append(node('span', 'wt-delay', number.format(incident.delayMinutes) + ' ' + copy.delay));
      if (heading.childElementCount) entry.append(heading);
      entry.append(node('p', 'wt-incident-description', incident.description));
      if (Number.isFinite(incident.kilometerMarker)) entry.append(node('p', 'wt-kilometer', copy.kilometer + ' ' + number.format(incident.kilometerMarker)));
      nodes.incidents.append(entry);
    }
    if (incidents.length > 2) nodes.incidents.append(node('li', 'wt-more', '+' + (incidents.length - 2) + ' ' + copy.more));

    const existing = [...nodes.forecast.querySelectorAll('button')];
    if (existing.length !== days.length || existing.some((button, index) => button.dataset.date !== days[index].date)) {
      nodes.forecast.replaceChildren(...days.map(day => {
        const button = node('button', 'wt-day');
        button.type = 'button';
        button.dataset.date = day.date;
        button.append(node('span', 'wt-day-label'), node('span', 'wt-day-condition'), node('span', 'wt-day-range'));
        return button;
      }));
    }
    [...nodes.forecast.children].forEach((button, index) => {
      const day = days[index];
      button.setAttribute('aria-pressed', String(state.selectedDate ? state.selectedDate === day.date : day.date === today));
      button.querySelector('.wt-day-label').textContent = dayLabel(day.date);
      button.querySelector('.wt-day-condition').textContent = condition(day.condition, language, copy);
      button.querySelector('.wt-day-range').textContent = Math.round(day.lowC) + '° / ' + Math.round(day.highC) + '°';
      button.setAttribute('aria-label', dayLabel(day.date) + ', ' + copy.low + ' ' + Math.round(day.lowC) + ' °C, ' + copy.high + ' ' + Math.round(day.highC) + ' °C');
    });
    nodes.forecast.hidden = days.length === 0;
    nodes.forecast.setAttribute('aria-label', copy.forecast);
    nodes['weather-source'].textContent = source(weather, copy, time);
    nodes['traffic-source'].textContent = source(traffic, copy, time);
    nodes.notice.hidden = !state.options.offline;
    nodes.notice.textContent = copy.offline;
  }

  window.weatherTrafficSlide = { create, update };
})();
