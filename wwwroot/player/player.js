const stage = document.querySelector('.stage');
const waiting = document.querySelector('#waiting');
const isMyTv = /^\/mytv\/?$/i.test(window.location.pathname);
const isOffline = window.location.hostname === 'castmenow-screensaver.test';
const playerApi = isMyTv ? '/api/player/mytv' : '/api/player';
const myTv = document.querySelector('#my-tv');
const myTvCode = document.querySelector('#my-tv-code');
const myTvStatus = document.querySelector('#my-tv-status');
const announcement = document.querySelector('#announcement');
const announcementLabel = document.querySelector('#announcement-label');
const announcementLogo = document.querySelector('#announcement-logo');
const announcementMotion = document.querySelector('#announcement-motion');
const birthday = document.querySelector('#birthday');
const extraSlide = document.querySelector('#extra-slide');
const weatherTraffic = document.querySelector('#weather-traffic');
const roomCalendar = document.querySelector('#room-calendar');
const background = document.querySelector('#announcement-background');
const title = document.querySelector('#title');
const message = document.querySelector('#message');
const photo = document.querySelector('#photo');
const webpage = document.querySelector('#webpage');
const webpageStatus = document.querySelector('#webpage-status');
const fullscreen = document.querySelector('#fullscreen');
const localInfo = document.querySelector('#local-info');
const localKicker = document.querySelector('#local-kicker');
const localHeading = document.querySelector('#local-heading');
const localCurrent = document.querySelector('#local-current');
const localSummary = document.querySelector('#local-summary');
const localValues = document.querySelector('#local-values');
const localHourly = document.querySelector('#local-hourly');
const hourlyHeading = document.querySelector('#hourly-heading');
const forecastHours = document.querySelector('#forecast-hours');
const localForecast = document.querySelector('#local-forecast');
const forecastHeading = document.querySelector('#forecast-heading');
const forecastDays = document.querySelector('#forecast-days');
const localSource = document.querySelector('#local-source');
let video = document.querySelector('#video');

const playerCopy = {
  en: {
    playlist: 'Cast.meNOW! playlist',
    connecting: 'Connecting to Cast.meNOW!…',
    waiting: 'Waiting for the controller or a playable loop. Retrying…',
    player: 'Player',
    announcement: 'Announcement',
    webpage: 'Website / HTML page',
    loadingWebpage: 'Loading page…',
    webpageUnavailable: 'This page could not be loaded. The loop will continue.',
    enterFullscreen: 'Go full screen',
    exitFullscreen: 'Exit full screen',
    fullscreenHelp: 'Use your browser’s full-screen command',
    weather: 'Local weather',
    traffic: 'Traffic nearby',
    localInformation: 'Local information',
    setLocation: 'Set this device’s country and postal code in the controller.',
    loadingLocal: 'Getting local information…',
    weatherUnavailable: 'Weather information is unavailable.',
    trafficUnavailable: 'Traffic information is unavailable.',
    weatherObservations: 'Weather observations',
    conditionUnavailable: 'Condition unavailable',
    precipitation: 'Precipitation',
    wind: 'Wind',
    hours: 'Next six hours',
    days: 'Five-day forecast',
    low: 'Low',
    high: 'high',
    metNorway: 'Forecast adapted from MET Norway',
    noIncidents: 'No reported traffic incidents.',
    oneIncident: 'reported traffic incident',
    manyIncidents: 'reported traffic incidents',
    roadArticle: 'the',
    onRoad: 'on',
    nearKilometer: 'near km',
    delay: 'min delay',
  },
  nl: {
    playlist: 'Cast.meNOW!-afspeellijst',
    connecting: 'Verbinding maken met Cast.meNOW!…',
    waiting: 'Wachten op de controller of een afspeelbare afspeellijst. Opnieuw proberen…',
    player: 'Speler',
    announcement: 'Mededeling',
    webpage: 'Website / HTML-pagina',
    loadingWebpage: 'Pagina laden…',
    webpageUnavailable: 'Deze pagina kon niet worden geladen. De afspeellijst gaat verder.',
    enterFullscreen: 'Volledig scherm',
    exitFullscreen: 'Volledig scherm verlaten',
    fullscreenHelp: 'Gebruik de functie voor volledig scherm in uw browser',
    weather: 'Lokaal weer',
    traffic: 'Verkeer in de buurt',
    localInformation: 'Lokale informatie',
    setLocation: 'Stel het land en de postcode van dit apparaat in via de controller.',
    loadingLocal: 'Lokale informatie ophalen…',
    weatherUnavailable: 'Weerinformatie is niet beschikbaar.',
    trafficUnavailable: 'Verkeersinformatie is niet beschikbaar.',
    weatherObservations: 'Weerwaarnemingen',
    conditionUnavailable: 'Onbekend',
    precipitation: 'Neerslag',
    wind: 'Wind',
    hours: 'Komende zes uur',
    days: 'Vijfdaagse verwachting',
    low: 'Minimum',
    high: 'maximum',
    metNorway: 'Verwachting gebaseerd op MET Norway',
    noIncidents: 'Geen gemelde verkeersincidenten.',
    oneIncident: 'gemeld verkeersincident',
    manyIncidents: 'gemelde verkeersincidenten',
    roadArticle: 'de',
    onRoad: 'op',
    nearKilometer: 'bij km',
    delay: 'min vertraging',
  },
};
const dutchConditions = {
  Clear: 'Helder',
  'Mostly clear': 'Vrij helder',
  'Partly cloudy': 'Deels bewolkt',
  Cloudy: 'Bewolkt',
  Rain: 'Regen',
  Sleet: 'Natte sneeuw',
  Snow: 'Sneeuw',
  Thunderstorms: 'Onweer',
  Fog: 'Mist',
};
const hourlyForecastWindow = 6 * 60 * 60 * 1000;
const warningIcon = 'M12 3 2 21h20L12 3Z M12 9v5m0 3v.5';
const sunIcon = 'M12 2v2m0 16v2M2 12h2m16 0h2M5 5l1.5 1.5m11 11L19 19M5 19l1.5-1.5m11-11L19 5 M16 12a4 4 0 1 1-8 0 4 4 0 0 1 8 0Z';
const cloudIcon = 'M6 15h12a3.5 3.5 0 0 0 .3-7A5 5 0 0 0 9 7a4 4 0 0 0-3 8Z';
const forecastIcons = {
  Clear: sunIcon,
  'Mostly clear': sunIcon,
  'Partly cloudy': 'M8 2v2M2 8h2M3.5 3.5 5 5m6 0 1.5-1.5M5 11a4.3 4.3 0 0 1 7-5 M7.5 19h11a3.5 3.5 0 1 0 .3-7A4.7 4.7 0 0 0 10 11a4.3 4.3 0 0 0-2.5 8Z',
  Cloudy: cloudIcon,
  Rain: `${cloudIcon} M8 18l-1 3m6-3-1 3m6-3-1 3`,
  Sleet: `${cloudIcon} M8 18l-1 3m6-3v3m5-3-1 3`,
  Snow: `${cloudIcon} M8 18v3m-1.5-1.5h3M16 18v3m-1.5-1.5h3`,
  Thunderstorms: `${cloudIcon} M13 16l-3 3h3l-2 3`,
  Fog: `${cloudIcon} M4 18h16m-13 3h10`,
};

let activeVersion;
let activeItems;
let locationRevision;
let language = 'en';
let copy = playerCopy.en;
let formats = playerFormats(language);
let localSnapshot;
let localInfoRequest;
let localInfoRequestedAt;
let images = new Map();
let slides = [];
let slideIndex = 0;
let slideSequence = 0;
let slideTimer;
let controlsTimer;
let weatherTrafficContent;
let calendarRequest;
let calendarRefreshTimer;
let calendarRepaintTimer;
let calendarSnapshot;
let calendarClockOffset;
let calendarContent;

announcementMotion.addEventListener('playing', () => {
  if (!announcementMotion.hidden) announcement.toggleAttribute('data-welcome-motion', true);
});

function playerFormats(language) {
  const locale = language === 'nl' ? 'nl-NL' : 'en-US';
  const timeOptions = { hour: '2-digit', minute: '2-digit' };
  const siteTime = { ...timeOptions, timeZone: 'Europe/Amsterdam' };
  return {
    date: new Intl.DateTimeFormat(locale, { weekday: 'short', month: 'short', day: 'numeric', timeZone: 'UTC' }),
    hour: new Intl.DateTimeFormat(language === 'nl' ? locale : 'en-GB', siteTime),
    trafficTime: new Intl.DateTimeFormat(locale, language === 'nl' ? siteTime : timeOptions),
    number: new Intl.NumberFormat(locale, { maximumFractionDigits: 1, useGrouping: false }),
  };
}

function setPlayerLanguage(country, defaultLanguage) {
  const hasCountry = typeof country === 'string' && country.length > 0;
  const dutch = hasCountry ? country.toUpperCase() === 'NL' : defaultLanguage === 'nl';
  const nextLanguage = dutch ? 'nl' : 'en';
  if (nextLanguage === language) return false;

  language = nextLanguage;
  copy = playerCopy[language];
  formats = playerFormats(language);
  document.documentElement.lang = language;
  stage.setAttribute('aria-label', copy.playlist);
  waiting.textContent = copy.connecting;
  announcementLabel.textContent = copy.announcement;
  hourlyHeading.textContent = copy.hours;
  forecastHeading.textContent = copy.days;
  updateFullscreenLabel();
  return true;
}

function updateFullscreenLabel() {
  fullscreen.textContent = document.fullscreenElement ? copy.exitFullscreen : copy.enterFullscreen;
}

function conditionLabel(condition, fallback) {
  if (language === 'nl') return Object.prototype.hasOwnProperty.call(dutchConditions, condition) ? dutchConditions[condition] : fallback;
  return condition || fallback;
}

function playerTitle(loop) {
  return `${loop.content?.displayName || copy.player} · Cast.meNOW!`;
}

function nextSlide() {
  showSlide((slideIndex + 1) % slides.length);
}

function showSlide(index) {
  clearTimeout(slideTimer);
  stopCalendar();
  const sequence = ++slideSequence;
  slideIndex = index;
  const slide = slides[index];
  announcement.hidden = slide.kind !== 'announcement';
  announcementMotion.pause();
  announcementMotion.hidden = true;
  announcement.toggleAttribute('data-welcome-motion', false);
  birthday.hidden = slide.kind !== 'birthday';
  extraSlide.hidden = slide.kind !== 'event' && slide.kind !== 'employee';
  extraSlide.replaceChildren();
  weatherTraffic.hidden = slide.kind !== 'weather-traffic';
  weatherTraffic.replaceChildren();
  weatherTrafficContent = undefined;
  roomCalendar.hidden = slide.kind !== 'room-calendar';
  let duration = slide.seconds || 6;
  photo.hidden = slide.kind !== 'image';
  localInfo.hidden = slide.kind !== 'weather' && slide.kind !== 'traffic';
  video.hidden = true;
  video.pause();
  video.removeAttribute('src');
  video.load();
  webpage.hidden = slide.kind !== 'webpage';
  webpage.querySelector('iframe')?.remove();

  if (slide.kind === 'video') {
    playVideo(slide.url, sequence);
    return;
  }

  if (slide.kind === 'room-calendar') {
    duration = Math.min(60, Math.max(2, Number(slide.seconds) || 30));
    startCalendar(slide, sequence);
  } else if (slide.kind === 'weather-traffic') {
    duration = Math.min(60, Math.max(2, Number(slide.seconds) || 30));
    updateLocalInfo(slide.kind);
  } else if (slide.kind === 'webpage') {
    duration = Math.min(60, Math.max(2, Number(slide.seconds) || 6));
    showWebpage(slide, sequence);
  } else if (!localInfo.hidden) {
    updateLocalInfo(slide.kind);
  } else if (slide.kind === 'birthday') {
    birthday.replaceChildren(birthdaySlides.create(slide, {
      templateId: slide.announcementTemplate,
      backgroundUrl: images.get(slide.backgroundUrl),
      language,
      celebrate: true,
    }));
  } else if (!extraSlide.hidden) {
    const content = extraSlides.create(slide, {
      templateId: slide.announcementTemplate,
      backgroundUrl: images.get(slide.backgroundUrl),
      language,
    });
    extraSlide.append(content);
    duration = Math.max(duration, extraSlides.startStoryScroll(content));
  } else if (slide.kind === 'announcement') {
    const welcome = slide.announcementTemplate === 'eltra-welcome';
    const template = welcome ? 'eltra' : slide.announcementTemplate;
    const branded = template === 'eltra' || template === 'vanwees';
    announcement.classList.toggle('announcement-template', branded);
    announcementLabel.hidden = slide.hideAnnouncementLabel ?? welcome;
    announcementLayout.apply(announcement, slide);
    announcement.toggleAttribute('data-dense', branded && ((slide.title?.length || 0) > 60 || (slide.message?.length || 0) > 240));
    announcementLogo.hidden = !branded;
    if (branded) {
      announcement.dataset.template = template;
      announcementLogo.src = '/player/brands/' + template + '.svg';
      announcementLogo.alt = template === 'eltra' ? 'Eltra' : 'Van Wees';
    } else {
      delete announcement.dataset.template;
      announcementLogo.removeAttribute('src');
    }
    title.textContent = slide.title;
    message.textContent = slide.message;
    title.style.color = slide.titleColor ?? '';
    message.style.color = slide.messageColor ?? '';
    const templateImageUrl = branded ? '/player/brands/' + template + '-hero.jpg' : null;
    const moving = welcome && !slide.backgroundUrl;
    const imageUrl = moving ? null : slide.backgroundUrl ? images.get(slide.backgroundUrl) : templateImageUrl;
    background.hidden = !imageUrl;
    if (imageUrl) background.src = imageUrl;
    else background.removeAttribute('src');
    if (moving) {
      announcementMotion.hidden = false;
      if (!announcementMotion.hasAttribute('src')) {
        announcementMotion.poster = templateImageUrl;
        announcementMotion.src = '/player/brands/eltra-motion.mp4';
      }
      if (announcementMotion.readyState > 0) announcementMotion.currentTime = 0;
      announcementMotion.play().catch(() => {});
    }
  } else {
    photo.src = images.get(slide.url);
    photo.alt = slide.name || '';
  }
  slideTimer = window.setTimeout(nextSlide, duration * 1000);
}

function showWebpage(slide, sequence) {
  webpageStatus.hidden = false;
  webpageStatus.textContent = copy.loadingWebpage;
  let url;
  try {
    url = new URL(slide.url, window.location.href);
    if (!slide.url || !['http:', 'https:'].includes(url.protocol) || url.username || url.password) throw new Error('Unsupported page URL.');
  } catch {
    webpageStatus.textContent = copy.webpageUnavailable;
    return;
  }

  const frame = document.createElement('iframe');
  frame.className = 'webpage-frame';
  frame.title = slide.title || slide.name || copy.webpage;
  // An opaque origin keeps uploaded HTML isolated from controller and player state.
  const remoteOrigin = /^https?:\/\//i.test(slide.url) && url.origin !== window.location.origin;
  frame.setAttribute('sandbox', 'allow-scripts allow-forms' + (remoteOrigin ? ' allow-same-origin' : ''));
  frame.referrerPolicy = 'no-referrer';
  frame.addEventListener('load', () => {
    if (sequence === slideSequence) webpageStatus.hidden = true;
  });
  frame.addEventListener('error', () => {
    if (sequence === slideSequence) {
      webpageStatus.hidden = false;
      webpageStatus.textContent = copy.webpageUnavailable;
    }
  });
  frame.src = url.href;
  webpage.prepend(frame);
}

function localInfoNow() {
  return localSnapshot ? localSnapshot.clockOffset + performance.now() : Date.now();
}

function stopCalendar() {
  clearTimeout(calendarRefreshTimer);
  clearTimeout(calendarRepaintTimer);
  calendarRequest?.abort();
  calendarRequest = undefined;
  calendarSnapshot = undefined;
  calendarClockOffset = undefined;
  calendarContent = undefined;
  roomCalendar.replaceChildren();
}

function startCalendar(slide, sequence) {
  const active = () => sequence === slideSequence && !roomCalendar.hidden;
  const paint = () => {
    if (!active()) return;
    const now = calendarClockOffset === undefined ? Date.now() : calendarClockOffset + performance.now();
    const options = { language, now, offline: isOffline };
    if (!calendarContent) {
      calendarContent = calendarSlide.create({ ...options, snapshot: calendarSnapshot });
      roomCalendar.append(calendarContent);
    } else calendarSlide.update(calendarContent, calendarSnapshot, options);
    calendarRepaintTimer = setTimeout(paint, 1000);
  };
  async function refresh() {
    if (!active() || isOffline || !/^[a-f0-9]{32}$/i.test(slide.calendarSourceId || '')) return;
    const request = new AbortController();
    calendarRequest = request;
    const deadline = setTimeout(() => request.abort(), 10000);
    const startedAt = performance.now();
    try {
      const response = await fetch(`${playerApi}/calendars/${encodeURIComponent(slide.calendarSourceId)}`, {
        cache: 'no-store', signal: request.signal,
      });
      if (!response.ok) throw new Error('Calendar unavailable.');
      const data = await response.json();
      if (!active()) return;
      calendarSnapshot = data;
      const serverNow = Date.parse(data.serverNow);
      const serverDate = Date.parse(response.headers.get('Date'));
      calendarClockOffset = (Number.isFinite(serverNow) ? serverNow : Number.isFinite(serverDate) ? serverDate : Date.now()) - startedAt;
    } catch {
      if (active()) calendarSnapshot = { status: 'error' };
    } finally {
      clearTimeout(deadline);
      if (calendarRequest === request) calendarRequest = undefined;
      if (active()) {
        clearTimeout(calendarRepaintTimer);
        paint();
        calendarRefreshTimer = setTimeout(refresh, 15000);
      }
    }
  }
  if (!slide.calendarSourceId) calendarSnapshot = null;
  paint();
  refresh();
}

window.addEventListener('pagehide', stopCalendar);
window.addEventListener('pageshow', event => {
  if (event.persisted && slides[slideIndex]?.kind === 'room-calendar') showSlide(slideIndex);
});
window.addEventListener('offline', () => {
  if (!roomCalendar.hidden) {
    calendarRequest?.abort();
    calendarSnapshot = { status: 'error' };
    if (calendarContent) calendarSlide.update(calendarContent, calendarSnapshot, { language, now: Date.now(), offline: isOffline });
  }
});

function currentFeed(kind) {
  const feed = localSnapshot?.data[kind];
  return feed && Date.parse(feed.expiresAt) > localInfoNow() ? feed : null;
}

function updateLocalInfo(kind) {
  if (kind === 'weather-traffic') renderWeatherTraffic();
  else renderLocalInfo(kind);
  const fresh = kind === 'weather-traffic' ? currentFeed('weather') && currentFeed('traffic') : currentFeed(kind);
  if (isOffline || fresh || localInfoRequest
    || (localInfoRequestedAt !== undefined && performance.now() - localInfoRequestedAt < 15_000)) return;

  const requestedAt = performance.now();
  localInfoRequestedAt = requestedAt;
  const request = fetch(`${playerApi}/local-info`, { signal: timeoutSignal(8000) })
    .then(async response => {
      if (!response.ok) return null;
      const data = await response.json();
      if (data == null) return null;

      // Anchor controller time to the start of the request so network time cannot extend freshness.
      const controllerDate = Date.parse(response.headers.get('Date'));
      const clockOffset = Number.isFinite(controllerDate)
        ? controllerDate - requestedAt
        : Date.now() - performance.now();
      return { data, clockOffset };
    })
    .catch(() => null);
  localInfoRequest = request;
  request.then(snapshot => {
    if (localInfoRequest !== request) return;
    localInfoRequest = undefined;
    localSnapshot = snapshot ?? localSnapshot ?? null;
    if (!localInfo.hidden) renderLocalInfo(localInfo.dataset.kind);
    if (!weatherTraffic.hidden) renderWeatherTraffic();
  });
}

function renderWeatherTraffic() {
  const snapshot = localSnapshot === undefined ? undefined : localSnapshot?.data ?? null;
  const options = { language, now: localInfoNow(), offline: isOffline };
  if (!weatherTrafficContent) {
    weatherTrafficContent = weatherTrafficSlide.create({ ...options, snapshot });
    weatherTraffic.append(weatherTrafficContent);
  } else {
    weatherTrafficSlide.update(weatherTrafficContent, snapshot, options);
  }
}

function renderLocalInfo(kind) {
  const weather = kind === 'weather';
  const feed = currentFeed(kind);
  localInfo.dataset.kind = kind;
  localKicker.textContent = weather ? copy.weather : copy.traffic;
  localHeading.textContent = localSnapshot?.data.placeName || copy.localInformation;
  localCurrent.replaceChildren();
  localCurrent.hidden = true;
  localValues.replaceChildren();
  forecastHours.replaceChildren();
  localHourly.hidden = true;
  forecastDays.replaceChildren();
  localForecast.hidden = true;
  localSource.textContent = '';

  if (!feed) {
    localSummary.textContent = localSnapshot && !localSnapshot.data.placeName
      ? copy.setLocation
      : localSnapshot === undefined ? copy.loadingLocal : weather ? copy.weatherUnavailable : copy.trafficUnavailable;
    return;
  }

  if (weather) {
    if (Number.isFinite(feed.temperatureC)) {
      localCurrent.append(`${formats.number.format(Math.trunc(feed.temperatureC) || 0)} °C`);
      if (Object.hasOwn(forecastIcons, feed.condition)) localCurrent.append(slideIcon(forecastIcons[feed.condition]));
      localCurrent.hidden = false;
    }
    localSummary.textContent = conditionLabel(feed.condition, copy.weatherObservations);
    if (Number.isFinite(feed.precipitationMm)) addLocalValue(`${copy.precipitation} ${formats.number.format(feed.precipitationMm)} mm`);
    if (Number.isFinite(feed.windKph)) addLocalValue(`${copy.wind} ${formats.number.format(feed.windKph)} km/h`);
    renderHourlyForecast(feed.hourlyForecast);
    renderForecast(feed.forecast);
  } else {
    const incidents = Array.isArray(feed.incidents) ? feed.incidents : [];
    localSummary.textContent = incidents.length === 0 ? copy.noIncidents
      : `${formats.number.format(incidents.length)} ${incidents.length === 1 ? copy.oneIncident : copy.manyIncidents}`;
    for (const incident of incidents.slice(0, 3)) {
      const delay = Number.isFinite(incident.delayMinutes) && incident.delayMinutes > 0
        ? `${formats.number.format(incident.delayMinutes)} ${copy.delay}` : '';
      const road = incident.road && (/^[AN]\d+$/i.test(incident.road) ? `${copy.roadArticle} ${incident.road}` : incident.road);
      const kilometer = road && Number.isFinite(incident.kilometerMarker)
        ? `${copy.nearKilometer} ${formats.number.format(incident.kilometerMarker)}` : '';
      const description = [incident.description, kilometer, road && `${copy.onRoad} ${road}`].filter(Boolean).join(' ');
      addLocalValue([description, delay].filter(Boolean).join(' · '), true);
    }
  }

  const updated = Date.parse(feed.validAt || feed.fetchedAt);
  const time = Number.isFinite(updated) ? (weather ? formats.hour : formats.trafficTime).format(updated) : '';
  const source = weather && feed.source === playerCopy.en.metNorway ? copy.metNorway : feed.source;
  localSource.textContent = [source, time].filter(Boolean).join(' · ');
}

function renderHourlyForecast(forecast) {
  if (!Array.isArray(forecast)) return;
  const now = localInfoNow();
  const lastHour = now + hourlyForecastWindow;

  for (const hour of forecast) {
    const validAt = Date.parse(hour?.validAt);
    if (!(validAt > now && validAt <= lastHour) || !Number.isFinite(hour.temperatureC)) continue;

    const card = document.createElement('li');
    const time = document.createElement('time');
    time.dateTime = hour.validAt;
    time.textContent = formats.hour.format(validAt);
    const temperature = document.createElement('span');
    temperature.className = 'forecast-range';
    temperature.textContent = `${formats.number.format(Math.trunc(hour.temperatureC) || 0)} °C`;
    card.append(time, forecastConditions(hour.condition), temperature);
    forecastHours.append(card);
    if (forecastHours.childElementCount === 6) break;
  }

  localHourly.hidden = forecastHours.childElementCount === 0;
}

function renderForecast(forecast) {
  if (!Array.isArray(forecast)) return;

  for (const day of forecast.slice(0, 5)) {
    if (!day || !Number.isFinite(day.lowC) || !Number.isFinite(day.highC)) continue;
    // A forecast date belongs to the site's calendar, regardless of the player's time zone.
    const date = Date.parse(`${day.date}T00:00:00Z`);
    if (!Number.isFinite(date)) continue;

    const card = document.createElement('li');
    const dateLabel = document.createElement('time');
    dateLabel.dateTime = day.date;
    dateLabel.textContent = formats.date.format(date);

    const range = document.createElement('span');
    range.className = 'forecast-range';
    const low = formats.number.format(Math.round(day.lowC) || 0);
    const high = formats.number.format(Math.round(day.highC) || 0);
    range.textContent = `${low}° / ${high}°`;
    range.setAttribute('aria-label', `${copy.low} ${low} °C, ${copy.high} ${high} °C`);
    card.append(dateLabel, forecastConditions(day.condition), range);
    forecastDays.append(card);
  }

  localForecast.hidden = forecastDays.childElementCount === 0;
}

function forecastConditions(condition) {
  const conditions = document.createElement('div');
  conditions.className = 'forecast-conditions';
  const label = document.createElement('span');
  label.textContent = conditionLabel(condition, copy.conditionUnavailable);
  if (Object.hasOwn(forecastIcons, condition)) conditions.append(slideIcon(forecastIcons[condition]));
  conditions.append(label);
  return conditions;
}

function slideIcon(pathData) {
  const svg = document.createElementNS('http://www.w3.org/2000/svg', 'svg');
  svg.setAttribute('viewBox', '0 0 24 24');
  svg.setAttribute('aria-hidden', 'true');
  svg.setAttribute('focusable', 'false');
  const path = document.createElementNS(svg.namespaceURI, 'path');
  path.setAttribute('d', pathData);
  svg.append(path);
  return svg;
}

function addLocalValue(text, trafficIncident = false) {
  if (!text) return;
  const entry = document.createElement('li');
  if (trafficIncident) {
    entry.className = 'traffic-incident';
    const icon = slideIcon(warningIcon);
    icon.classList.add('traffic-warning');
    const detail = document.createElement('span');
    detail.textContent = text;
    entry.append(icon, detail);
  } else {
    entry.textContent = text;
  }
  localValues.append(entry);
}

function playVideo(url, sequence) {
  // A fresh element isolates asynchronous events from the previous video, including consecutive clips.
  const clip = video.cloneNode(false);
  video.replaceWith(clip);
  video = clip;
  clip.hidden = false;
  const advance = () => { if (sequence === slideSequence) nextSlide(); };
  const retryOrAdvance = () => {
    if (sequence !== slideSequence) return;
    clearTimeout(slideTimer);
    slideTimer = window.setTimeout(advance, slides.length === 1 ? 2000 : 0);
  };
  const waitForPlayback = () => {
    if (sequence !== slideSequence) return;
    clearTimeout(slideTimer);
    slideTimer = window.setTimeout(advance, 15_000);
  };

  clip.addEventListener('ended', advance);
  clip.addEventListener('error', retryOrAdvance);
  clip.addEventListener('waiting', waitForPlayback);
  clip.addEventListener('playing', () => {
    if (sequence === slideSequence) clearTimeout(slideTimer);
  });
  clip.src = url;
  waitForPlayback();
  clip.play().catch(retryOrAdvance);
}

function playlistSlides(loop) {
  if (Array.isArray(loop.items)) return loop.items;

  const content = loop.content;
  const textSlide = { kind: 'announcement', title: content.title, message: content.message, seconds: content.durationSeconds };
  const imageSlide = { kind: 'image', url: content.imageUrl, name: content.imageName, seconds: content.durationSeconds };
  const legacySlides = content.photoFirst ? [imageSlide, textSlide] : [textSlide, imageSlide];
  if (content.videoUrl) legacySlides.push({ kind: 'video', url: content.videoUrl });
  return legacySlides;
}

async function prepareImages(nextSlides) {
  const urls = new Set(nextSlides.flatMap(slide => slide.kind === 'image' ? [slide.url] : slide.backgroundUrl ? [slide.backgroundUrl] : []));
  const prepared = new Map();
  try {
    for (const url of urls) {
      const response = await fetch(url, { signal: timeoutSignal(8000) });
      if (!response.ok) throw new Error('A playlist image could not be downloaded.');
      const objectUrl = URL.createObjectURL(await response.blob());
      prepared.set(url, objectUrl);
      const image = new Image();
      if (typeof image.decode === 'function') {
        image.src = objectUrl;
        await image.decode();
      } else {
        await new Promise((resolve, reject) => {
          image.onload = resolve;
          image.onerror = reject;
          image.src = objectUrl;
        });
      }
    }
  } catch (error) {
    for (const objectUrl of prepared.values()) URL.revokeObjectURL(objectUrl);
    throw error;
  }
  return prepared;
}

async function activateLoop(loop) {
  const nextSlides = playlistSlides(loop);
  if (nextSlides.length === 0) throw new Error('The published loop is empty.');
  const preparedImages = await prepareImages(nextSlides);
  for (const objectUrl of images.values()) URL.revokeObjectURL(objectUrl);
  images = preparedImages;
  slides = nextSlides;
  activeVersion = loop.version;
  document.title = playerTitle(loop);
  waiting.hidden = true;
  showSlide(0);
}

function timeoutSignal(milliseconds) {
  if (typeof AbortSignal !== 'undefined' && typeof AbortSignal.timeout === 'function') {
    return AbortSignal.timeout(milliseconds);
  }
  if (typeof AbortController === 'undefined') return undefined;

  const controller = new AbortController();
  window.setTimeout(() => controller.abort(), milliseconds);
  return controller.signal;
}

async function startMyTv() {
  if (!navigator.cookieEnabled) {
    myTvStatus.textContent = 'Allow cookies in the TV browser, then reopen My TV.';
    return;
  }

  let retrySeconds = 3;
  try {
    const response = await fetch(`${playerApi}/session`, {
      method: 'POST',
      headers: { 'X-CastMeNow-TV': '1' },
      signal: timeoutSignal(8000),
    });
    if (response.status === 204) {
      myTv.hidden = true;
      waiting.hidden = false;
      checkForUpdate();
      return;
    }
    if (response.status === 429) {
      retrySeconds = Math.max(retrySeconds, Number(response.headers.get('Retry-After')) || 0);
      if (myTvCode.hidden) myTvStatus.textContent = (await response.json()).error;
    } else if (response.ok) {
      const { code } = await response.json();
      if (myTvCode.textContent !== code) myTvCode.textContent = code;
      myTvCode.hidden = false;
      const instructions = 'On the Windows controller, open Registered players → Pair TV and enter this code.';
      if (myTvStatus.textContent !== instructions) myTvStatus.textContent = instructions;
    } else {
      throw new Error('My TV session is unavailable.');
    }
  } catch {
    myTvStatus.textContent = 'Waiting for the Cast.meNOW! controller. Retrying…';
  }

  window.setTimeout(startMyTv, retrySeconds * 1000);
}

async function checkForUpdate() {
  try {
    const loopPath = isOffline ? '/loop.json' : `${playerApi}/loop?localSlides=true&birthdaySlides=true&eventEmployeeSlides=true&webpageSlides=true&weatherTrafficSlides=true&calendarSlides=true`;
    const response = await fetch(loopPath, { signal: timeoutSignal(8000) });
    if (isMyTv && response.status === 401) {
      if (activeVersion !== undefined) {
        window.location.reload();
      } else {
        myTvCode.hidden = true;
        myTvStatus.textContent = 'This browser could not save the pairing. Allow cookies, then reopen My TV.';
        waiting.hidden = true;
        myTv.hidden = false;
      }
      return;
    }
    if (!response.ok) throw new Error('The controller is unavailable.');

    const loop = await response.json();
    const languageChanged = setPlayerLanguage(loop.country, loop.defaultLanguage);
    stage.dataset.rotation = loop.rotationDegrees === 90 ? 90 : 0;
    const revision = loop.locationRevision ?? 0;
    if (languageChanged || revision !== locationRevision) {
      locationRevision = revision;
      localSnapshot = undefined;
      localInfoRequest = undefined;
      localInfoRequestedAt = undefined;
    }
    const items = JSON.stringify(loop.items ?? loop.content);
    if (loop.version !== activeVersion || items !== activeItems) {
      await activateLoop(loop);
      activeItems = items;
    } else if (languageChanged) {
      document.title = playerTitle(loop);
      const kind = slides[slideIndex]?.kind;
      if (kind === 'birthday' || kind === 'event' || kind === 'employee') showSlide(slideIndex);
    }
  } catch {
    if (activeVersion === undefined) waiting.textContent = copy.waiting;
  }

  if (!localInfo.hidden) updateLocalInfo(localInfo.dataset.kind);
  if (!weatherTraffic.hidden) updateLocalInfo('weather-traffic');

  if (activeVersion !== undefined && !isOffline) {
    try {
      await fetch(`${playerApi}/check-in`, {
        method: 'POST',
        headers: { 'Content-Type': 'application/json' },
        body: JSON.stringify({
          version: activeVersion,
          screenWidth: window.screen.width,
          screenHeight: window.screen.height,
          viewportWidth: window.innerWidth,
          viewportHeight: window.innerHeight,
          devicePixelRatio: window.devicePixelRatio
        }),
        signal: timeoutSignal(4000)
      });
    } catch {
      // The active loop keeps playing while the network is unavailable.
    }
  }

  window.setTimeout(checkForUpdate, 5000);
}

if (document.fullscreenEnabled) {
  fullscreen.hidden = false;
  document.addEventListener('pointermove', () => {
    document.body.classList.add('show-controls');
    clearTimeout(controlsTimer);
    controlsTimer = window.setTimeout(() => document.body.classList.remove('show-controls'), 2500);
  });

  fullscreen.addEventListener('click', async () => {
    try {
      if (document.fullscreenElement) await document.exitFullscreen();
      else await document.documentElement.requestFullscreen();
    } catch {
      fullscreen.textContent = copy.fullscreenHelp;
    }
  });

  document.addEventListener('fullscreenchange', updateFullscreenLabel);
}

if (isMyTv) {
  waiting.hidden = true;
  myTv.hidden = false;
  startMyTv();
} else {
  checkForUpdate();
}
