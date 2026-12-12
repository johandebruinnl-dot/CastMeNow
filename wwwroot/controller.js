const $ = id => document.getElementById(id);
const editorError = $('project-error');
const editorFeedback = $('project-feedback');
const projectName = $('project-name');
const newProjectDialog = $('project-dialog');
const mediaDialog = $('media-dialog');
const webpageDialog = $('webpage-dialog');
const announcementDialog = $('announcement-dialog');
const announcementTemplateInput = $('item-announcement-template');
const birthdayRows = $('birthday-rows');
const addBirthdayRow = $('add-birthday-row');
const birthdayHighlightInput = $('birthday-highlight');
const newProjectForm = $('new-project-form');
const newProjectName = $('new-project-name');
const newProjectError = $('new-project-error');
const mediaForm = $('media-form');
const previewScreen = $('preview-screen');
const mediaPreview = $('media-preview');
const addressInput = $('controller-address');
const addressFields = $('controller-address-fields');
const addressFeedback = $('controller-address-feedback');
const addressError = $('controller-address-error');
const languageInput = $('controller-language');
const languageFields = $('controller-language-fields');
const languageFeedback = $('controller-language-feedback');
const languageError = $('controller-language-error');
const mediaStorageInput = $('media-storage-path');
const mediaStorageFields = $('media-storage-fields');
const backupButton = $('download-controller-backup');
const publishButton = $('publish-project');
const publishTarget = $('publish-target');
const groupsPath = '/api/controller/groups';

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
const kindLabel = { announcement: 'Announcement', birthday: 'Birthday', event: 'Event', employee: 'New employee', image: 'Photo', video: 'Video', traffic: 'Traffic', weather: 'Weather', webpage: 'Webpage', 'weather-traffic': 'Weather & traffic', 'room-calendar': 'Room calendar' };
const announcementTemplates = new Map([
    ['', { name: 'Classic', description: 'Dark gradient with a simple text layout.' }],
    ['eltra', { name: 'Eltra', description: 'White masthead, blue machinery hero, and orange circuit artwork.', previewTitle: 'Engineering update' }],
    ['eltra-welcome', { name: 'Eltra Welcome', description: 'A muted video opener with an editable welcome headline.', previewTitle: 'Welcome to\nEltra Engineering', welcome: true }],
    ['vanwees', { name: 'Van Wees', description: 'White masthead, plum heading, and a left-side machinery photo.', previewTitle: 'UD and Crossply Technology' }],
]);
const imageTypes = ['image/png', 'image/jpeg', 'image/gif', 'image/webp'];
const imageAccept = 'image/png,image/jpeg,image/gif,image/webp,.png,.jpg,.jpeg,.gif,.webp';
const videoAccept = 'video/mp4,.mp4';
const webpageAccept = 'text/html,.html,.htm';
const webpageDuration = 30;
const defaultDuration = 6;
const localSlideDuration = 10;
const birthdaySlideDuration = 12;
const extraSlideDuration = { event: 12, employee: 20 };
const defaultBirthdayHighlight = '#dc4405';
const textColorTargets = {
    titleColor: '.announcement-copy strong, .announcement-template-title, .birthday-title, .extra-slide-title',
    messageColor: '.announcement-copy p, .announcement-template-message, .event-description, .employee-story-text',
    eventDetailsColor: '.event-details',
    birthdayNameColor: '.birthday-content',
};
const textColorControls = Array.from(document.querySelectorAll('[data-text-color]'), group => ({
    group,
    field: group.dataset.textColor,
    picker: group.querySelector('input'),
    reset: group.querySelector('button'),
}));
const birthdayRowLimit = 120;
const birthdayMonthLimit = 18;
const birthdayDaysPerMonth = [31, 29, 31, 30, 31, 30, 31, 31, 30, 31, 30, 31];
const birthdayMonths = Array.from({ length: 12 }, (_, month) => new Date(2000, month, 1).toLocaleString('en', { month: 'short' }));

let projects = [];
let project = null;
let copySourceId = null;
let activeProjectId = null;
let publishedVersion = 0;
let publications = [];
let publishTargetsKey = '';
let selectedId = null;
let dirty = false;
let busy = false;
let projectListKey = '';
let activityRevision = 0;
let refreshing = false;
let mediaMode = 'insert';
let pendingMedia = null;
let pendingObjectUrl = null;
let savedControllerAddress = '';
let savingControllerAddress = false;
let savedPlayerLanguage = 'en';
let savingPlayerLanguage = false;
let savedMediaStoragePath = '';
let savingMediaStorage = false;
let shuttingDown = false;
let deliveryTimer;
let weatherTrafficPreviewRequest;
let weatherTrafficPreviewTimer;
let weatherTrafficPreviewExpiryTimer;
let weatherTrafficPreviewPlayersKey = '';
let calendarSources = [];
let calendarPreviewRequest;
let calendarPreviewTimer;
let calendarPreviewExpiryTimer;
let templateGalleries = [];
let projectView = 'editor';

const deviceDetails = $('device-details');
const deviceEmpty = $('device-empty');
const deviceSelect = $('device-select');
const deviceEditor = $('device-editor');
const deviceFields = $('device-fields');
const deviceFeedback = $('device-feedback');
const deviceError = $('device-error');
const deviceOnline = $('device-online');
const deviceGroup = $('device-group');
const applyDeviceGroup = $('apply-device-group');
const playerGroupControls = $('player-group-controls');
const newPlayerGroup = $('new-player-group');
const groupFeedback = $('player-groups-feedback');
const groupError = $('player-groups-error');
const deviceInputs = {
    friendlyName: $('device-name'),
    country: $('device-country'),
    postalCode: $('device-postal-code'),
    rotationDegrees: $('device-rotation'),
    notes: $('device-notes'),
};
let devices = [];
let deviceOptionsKey = '';
let devicePublications = new Map();
let groups = [];
let groupsReady = false;
let groupListKey = '';
let groupOptionsKey = '';
const deviceEdits = new Map();
const deviceGroupEdits = new Map();

async function requestState(path, body, method = body === undefined ? 'GET' : 'POST') {
    const options = { method, cache: 'no-store' };
    if (method !== 'GET') {
        options.headers = { 'X-CastMeNow-Editor': '1' };
    }
    if (body instanceof FormData) {
        options.body = body;
    } else if (body !== undefined) {
        options.headers['Content-Type'] = 'application/json';
        options.body = JSON.stringify(body);
    }
    const response = await fetch(path, options);
    if (!response.ok) {
        const payload = await response.json().catch(() => null);
        throw new Error(payload?.error || 'The controller returned HTTP ' + response.status + '.');
    }
    return response.status === 204 ? null : response.json();
}

function projectPath(id = project.id) {
    return '/api/controller/projects/' + encodeURIComponent(id);
}

function devicePath(id) {
    return '/api/controller/devices/' + encodeURIComponent(id);
}

function playerGroupPath(id) {
    return groupsPath + '/' + encodeURIComponent(id);
}

function selectedItem() {
    return project?.items.find(item => item.id === selectedId);
}

function assetFor(id) {
    return project?.media.find(asset => asset.id === id);
}

function itemName(item) {
    if (item.kind === 'webpage') {
        return item.title?.trim() || assetFor(item.assetId)?.name || item.websiteUrl || 'Webpage';
    }
    if (item.kind === 'announcement') {
        return item.title?.trim() || 'Untitled announcement';
    }
    if (item.kind === 'birthday') {
        return item.title?.trim() || 'Monthly birthdays';
    }
    if (isExtraSlide(item)) {
        return item.title?.trim() || kindLabel[item.kind];
    }
    return assetFor(item.assetId)?.name || kindLabel[item.kind];
}

function itemTiming(item) {
    return item.kind === 'video' ? 'Plays to end' : (item.seconds ?? slideDuration(item)) + ' sec';
}

function isExtraSlide(item) {
    return item?.kind === 'event' || item?.kind === 'employee';
}

function usesAnnouncementTemplate(item) {
    return item?.kind === 'announcement' || item?.kind === 'birthday' || isExtraSlide(item);
}

function announcementTemplateId(item) {
    return usesAnnouncementTemplate(item) && announcementTemplates.has(item.announcementTemplate)
        ? item.announcementTemplate : '';
}

function itemDetails(item) {
    const templateId = announcementTemplateId(item);
    const template = templateId ? ' · ' + announcementTemplates.get(templateId).name : '';
    return kindLabel[item.kind] + template + ' · ' + itemTiming(item);
}

function isLocalSlide(kind) {
    return kind === 'traffic' || kind === 'weather';
}

function slideDuration(item) {
    if (item?.kind === 'room-calendar') return 30;
    if (item?.kind === 'weather-traffic') return 30;
    if (item?.kind === 'webpage') return webpageDuration;
    if (item?.kind === 'birthday') return birthdaySlideDuration;
    return extraSlideDuration[item?.kind] ?? (isLocalSlide(item?.kind) ? localSlideDuration : defaultDuration);
}

function renderProjects() {
    const publishedProjects = new Set(publications.map(publication => publication.projectId));
    const key = JSON.stringify([projects.map(({ id, name }) => [id, name]), project?.id, activeProjectId, [...publishedProjects], busy]);
    if (key === projectListKey) {
        return;
    }
    projectListKey = key;
    $('project-list-empty').hidden = projects.length > 0;
    $('project-list-empty').textContent = 'Create a project to start a new cycle.';
    $('project-list').replaceChildren(...projects.map(saved => {
        const row = document.createElement('li');
        const button = document.createElement('button');
        const name = document.createElement('strong');
        const detail = document.createElement('span');

        button.type = 'button';
        button.className = 'project-choice';
        button.disabled = busy;
        if (saved.id === project?.id) {
            button.setAttribute('aria-current', 'true');
        }

        name.textContent = saved.name;
        detail.textContent = saved.id === activeProjectId
            ? (publications.length ? 'Default for other displays' : 'Published to all displays')
            : publishedProjects.has(saved.id) ? 'Published to selected displays' : 'Saved project';
        if (saved.id === activeProjectId || publishedProjects.has(saved.id)) {
            detail.className = 'project-live';
        }
        button.append(name, detail);
        button.addEventListener('click', () => openProject(saved.id));
        row.append(button);
        return row;
    }));
}

function isProjectPublished(id) {
    return id === activeProjectId || publications.some(publication => publication.projectId === id);
}

function updateProjectActions() {
    $('new-project').disabled = busy;
    $('project-workspace').inert = busy;
    const isPublished = project && isProjectPublished(project.id);
    $('delete-project').disabled = busy || !project || isPublished;
    $('delete-project').title = isPublished ? 'Publish another project to the same destinations before deleting this one.' : '';
    $('copy-project').disabled = busy || !project;
    $('export-project').disabled = busy || !project?.items.length;
    $('save-project').disabled = busy || !dirty;
    updatePublishButton();
    $('project-state').textContent = dirty ? 'Unsaved changes' : 'Saved project';
    $('project-state').dataset.state = dirty ? 'unsaved' : 'saved';
    for (const gallery of templateGalleries) gallery.refresh();
}

function updatePublishButton() {
    const destination = selectedPublishTarget();
    publishTarget.disabled = busy || !project?.items.length;
    publishButton.disabled = publishTarget.disabled || !destination;
    publishButton.setAttribute('aria-label', destination ? 'Publish to ' + destination.label : 'Choose a publish destination');
}

function selectedPublishTarget() {
    const option = publishTarget.selectedOptions[0];
    if (!option || option.disabled) return null;
    const { targetType, targetId, targetName } = option.dataset;
    if (targetType === 'all') return { body: { targetType }, label: 'all devices' };
    return { body: { targetType, targetId }, label: `${targetType === 'group' ? 'group' : 'player'} “${targetName}”` };
}

function renderPublishTargets(registered) {
    const destinations = [
        ['Groups', 'group', groups.map(group => [group.id, group.name])],
        ['Registered players', 'device', registered.map(device => [device.deviceId, deviceName(device)])],
    ];
    const key = JSON.stringify(destinations);
    if (key === publishTargetsKey) return;
    publishTargetsKey = key;

    const selected = publishTarget.value;
    const all = new Option('All devices', 'all');
    all.dataset.targetType = 'all';
    publishTarget.replaceChildren(all);
    for (const [label, type, entries] of destinations) {
        if (!entries.length) continue;
        const list = document.createElement('optgroup');
        list.label = label;
        list.append(...entries.map(([id, name]) => {
            const option = new Option(`${type === 'group' ? 'Group' : 'Player'} · ${name}`, type + ':' + id);
            Object.assign(option.dataset, { targetType: type, targetId: id, targetName: name });
            return option;
        }));
        publishTarget.append(list);
    }
    if (selected && !Array.from(publishTarget.options).some(option => option.value === selected)) {
        const unavailable = new Option('Destination unavailable', selected);
        unavailable.disabled = true;
        publishTarget.prepend(unavailable);
    }
    publishTarget.value = selected || 'all';
    updatePublishButton();
}

function markDirty() {
    dirty = true;
    editorError.textContent = '';
    editorFeedback.textContent = '';
    updateProjectActions();
}

function renderSequence() {
    const items = project?.items ?? [];
    $('slide-count').textContent = items.length === 1 ? '1 item' : items.length + ' items';
    $('sequence-empty').hidden = items.length > 0;
    $('sequence-list').replaceChildren(...items.map((item, index) => {
        const row = document.createElement('li');
        const button = document.createElement('button');
        const order = document.createElement('span');
        const icon = document.createElement('span');
        const details = document.createElement('span');
        const name = document.createElement('strong');
        const detail = document.createElement('span');

        button.type = 'button';
        button.className = 'sequence-item';
        if (item.id === selectedId) {
            button.setAttribute('aria-current', 'true');
        }
        order.className = 'sequence-number';
        order.textContent = String(index + 1).padStart(2, '0');
        icon.className = 'item-symbol';
        icon.dataset.kind = item.kind;
        icon.setAttribute('aria-hidden', 'true');
        icon.textContent = { announcement: 'Aa', birthday: 'BD', event: 'EV', employee: 'NE', image: '▧', video: '▶', traffic: 'T', weather: 'W', webpage: '↗', 'weather-traffic': 'W/T', 'room-calendar': 'CAL' }[item.kind];
        const image = item.kind === 'image' ? assetFor(item.assetId) : null;
        if (image) {
            const thumb = document.createElement('img');
            thumb.src = image.url;
            thumb.alt = '';
            thumb.loading = 'lazy';
            icon.replaceChildren(thumb);
        }

        details.className = 'item-summary';
        name.textContent = itemName(item);
        detail.textContent = itemDetails(item);
        details.append(name, detail);
        button.append(order, icon, details);
        button.addEventListener('click', () => {
            selectItem(item.id);
            $('sequence-list').querySelector('[aria-current="true"]')?.focus();
        });
        row.append(button);
        return row;
    }));

    const index = items.findIndex(item => item.id === selectedId);
    $('item-actions').hidden = index < 0;
    $('move-up').disabled = index <= 0;
    $('move-down').disabled = index < 0 || index === items.length - 1;
}

function drawScreen(screen, item, asset, background, { playback = false, now, language = 'en' } = {}) {
    screen.replaceChildren();
    if (!item) {
        const placeholder = document.createElement('p');
        placeholder.className = 'screen-empty';
        placeholder.textContent = screen === mediaPreview ? 'Choose media to preview it.' : 'Select an item from the loop.';
        screen.append(placeholder);
        return;
    }
    if (item.kind === 'weather-traffic') {
        screen.append(weatherTrafficSlide.create({
            language,
            now: now instanceof Date ? now.getTime() : now,
            offline: playback || screen !== previewScreen,
        }));
        return;
    }
    if (item.kind === 'room-calendar') {
        screen.append(calendarSlide.create({
            language,
            now: now instanceof Date ? now.getTime() : now,
            offline: playback || screen !== previewScreen,
        }));
        return;
    }
    if (item.kind === 'webpage') {
        const source = asset?.url || item.websiteUrl;
        let url;
        try {
            url = new URL(source, window.location.href);
            const supported = ['http:', 'https:'].includes(url.protocol) || (asset?.file && url.protocol === 'blob:');
            if (!source || !supported || url.username || url.password) throw new Error('Unsupported address.');
        } catch {
            const placeholder = document.createElement('p');
            placeholder.className = 'screen-empty';
            placeholder.textContent = 'Enter a complete HTTP or HTTPS address to preview the page.';
            screen.append(placeholder);
            return;
        }
        const frame = document.createElement('iframe');
        frame.className = 'webpage-frame';
        frame.title = item.title || asset?.name || 'Webpage preview';
        const remote = ['http:', 'https:'].includes(url.protocol) && url.origin !== window.location.origin;
        frame.setAttribute('sandbox', 'allow-scripts allow-forms' + (remote ? ' allow-same-origin' : ''));
        frame.referrerPolicy = 'no-referrer';
        frame.src = url.href;
        screen.append(frame);
        return;
    }
    if (item.kind === 'birthday') {
        screen.append(birthdaySlides.create(item, {
            templateId: announcementTemplateId(item),
            backgroundUrl: background?.url,
            language,
            celebrate: playback || screen === previewScreen,
            now,
        }));
        return;
    }
    if (isExtraSlide(item)) {
        const slide = extraSlides.create(item, {
            templateId: announcementTemplateId(item),
            backgroundUrl: background?.url,
            language,
        });
        screen.append(slide);
        if (item.kind === 'employee' && item.employeeScroll !== false
            && screen === previewScreen && document.fullscreenElement === previewScreen) {
            extraSlides.startStoryScroll(slide);
        }
        return;
    }
    const localSlide = isLocalSlide(item.kind);
    if (item.kind === 'announcement' || localSlide) {
        const templateId = announcementTemplateId(item);
        const welcome = templateId === 'eltra-welcome';
        const brandId = welcome ? 'eltra' : templateId;
        const slide = document.createElement('div');
        slide.className = templateId ? 'announcement-template' : 'announcement-screen';
        if (localSlide) slide.dataset.localKind = item.kind;
        if (templateId) {
            slide.dataset.template = brandId;
            slide.toggleAttribute('data-dense', (item.title?.length || 0) > 60 || (item.message?.length || 0) > 240);
        }
        const imageUrl = background?.url || (brandId ? '/player/brands/' + brandId + '-hero.jpg' : null);
        let motion;
        if (welcome && !background && playback) {
            const image = document.createElement('img');
            image.className = 'announcement-template-image';
            image.dataset.motionSource = '/player/brands/eltra-motion.mp4';
            image.src = imageUrl;
            image.alt = '';
            slide.append(image);
            slide.toggleAttribute('data-welcome-motion', true);
        } else if (welcome && !background && screen === previewScreen) {
            motion = document.createElement('video');
            motion.className = 'announcement-template-image';
            motion.muted = motion.defaultMuted = motion.loop = motion.autoplay = motion.playsInline = true;
            motion.poster = imageUrl;
            motion.addEventListener('playing', () => slide.toggleAttribute('data-welcome-motion', true), { once: true });
            motion.src = '/player/brands/eltra-motion.mp4';
            slide.append(motion);
        } else if (imageUrl) {
            const image = document.createElement('img');
            image.src = imageUrl;
            image.alt = '';
            image.className = templateId ? 'announcement-template-image' : 'announcement-backdrop';
            slide.append(image);
        }

        const copy = document.createElement('div');
        copy.className = templateId ? 'announcement-template-copy' : 'announcement-copy';
        const heading = document.createElement('strong');
        const message = document.createElement('p');
        const eyebrow = document.createElement('span');
        eyebrow.className = templateId ? 'announcement-template-label' : 'eyebrow';
        if (templateId) {
            heading.className = 'announcement-template-title';
            message.className = 'announcement-template-message';
        }
        const dutch = language === 'nl';
        eyebrow.textContent = localSlide ? (dutch ? 'Lokale informatie' : 'Local update')
            : (dutch ? 'Mededeling' : 'Announcement');
        eyebrow.hidden = !localSlide && (item.hideAnnouncementLabel ?? welcome);
        heading.textContent = localSlide && dutch ? (item.kind === 'weather' ? 'Weer' : 'Verkeer')
            : localSlide ? kindLabel[item.kind] : (item.title || (item.message ? '' : 'Your announcement'));
        if (localSlide && playback) {
            message.textContent = dutch ? 'Deze dia heeft een live controllerverbinding nodig.'
                : 'This slide requires a live controller connection.';
        } else {
            message.textContent = localSlide ? 'Uses the country and postal code saved for each player.' : (item.message || '');
        }
        copy.append(eyebrow, heading, message);
        slide.append(copy);
        if (templateId) {
            const logo = document.createElement('img');
            logo.className = 'announcement-template-logo';
            logo.src = '/player/brands/' + brandId + '.svg';
            logo.alt = announcementTemplates.get(brandId).name;
            slide.append(logo);
        }
        if (!localSlide) {
            if (item.titleColor) heading.style.color = item.titleColor;
            if (item.messageColor) message.style.color = item.messageColor;
            announcementLayout.apply(slide, item);
        }
        screen.append(slide);
        motion?.play().catch(() => {});
        return;
    }
    if (!asset) {
        return;
    }
    if (item.kind === 'video') {
        if (playback) {
            screen.dataset.videoSource = asset.url;
            return;
        }
        const video = document.createElement('video');
        video.src = asset.url;
        video.controls = true;
        video.preload = 'metadata';
        video.playsInline = true;
        video.setAttribute('aria-label', asset.name);
        screen.append(video);
    } else {
        const image = document.createElement('img');
        image.src = asset.url;
        image.alt = asset.name;
        screen.append(image);
    }
}

function renderPreview(redraw = true) {
    const item = selectedItem();
    $('fullscreen-preview').hidden = !item || !document.fullscreenEnabled;
    $('preview-caption').textContent = item
        ? 'Item ' + (project.items.indexOf(item) + 1) + ' of ' + project.items.length + ' · ' + itemDetails(item)
        : 'Select an item to see how it will look on the TV.';
    if (redraw) {
        stopWeatherTrafficPreview();
        stopCalendarPreview();
        drawScreen(previewScreen, item, assetFor(item?.assetId), assetFor(item?.backgroundAssetId));
        updateTextColorControls(item);
        if (item?.kind === 'weather-traffic') startWeatherTrafficPreview();
        if (item?.kind === 'room-calendar') startCalendarPreview();
    }
}

function stopWeatherTrafficPreview() {
    clearTimeout(weatherTrafficPreviewTimer);
    clearTimeout(weatherTrafficPreviewExpiryTimer);
    weatherTrafficPreviewRequest?.abort();
    weatherTrafficPreviewRequest = null;
}

function updateWeatherTrafficPreviewPlayers() {
    const candidates = devices.filter(device => device.country && device.postalCode);
    const choices = candidates.map(device => [device.deviceId, deviceName(device), device.country, device.postalCode]);
    const key = JSON.stringify(choices);
    if (key === weatherTrafficPreviewPlayersKey) return false;
    weatherTrafficPreviewPlayersKey = key;
    const input = $('weather-traffic-preview-player');
    const previous = input.value;
    const target = selectedPublishTarget()?.body;
    const preferred = target?.targetType === 'device' ? target.targetId : previous;
    input.replaceChildren(...choices.map(([id, name, country, postalCode]) => new Option(`${name} · ${country} ${postalCode}`, id)));
    if (!choices.length) input.append(new Option('Set a player country and postal code first', ''));
    input.disabled = !choices.length;
    if (choices.some(([id]) => id === previous)) input.value = previous;
    else if (choices.some(([id]) => id === preferred)) input.value = preferred;
    return true;
}

function startWeatherTrafficPreview() {
    const device = devices.find(entry => entry.deviceId === $('weather-traffic-preview-player').value);
    const surface = previewScreen.firstElementChild;
    const status = $('weather-traffic-preview-status');
    if (!device || !surface) {
        status.textContent = 'Set the country and postal code for a player under Registered Players to preview live feeds.';
        return;
    }
    const language = device.country.toUpperCase() === 'NL' ? 'nl' : 'en';
    let snapshot = null;
    let clockOffset = Date.now() - performance.now();
    status.textContent = 'Loading live feeds…';
    const stillSelected = () => surface.isConnected && selectedItem()?.kind === 'weather-traffic'
        && $('weather-traffic-preview-player').value === device.deviceId;
    function repaint() {
        clearTimeout(weatherTrafficPreviewExpiryTimer);
        if (!stillSelected()) return;
        const now = clockOffset + performance.now();
        weatherTrafficSlide.update(surface, snapshot, { language, now });
        const expiries = [snapshot?.weather, snapshot?.traffic]
            .map(feed => Date.parse(feed?.expiresAt)).filter(expiry => expiry > now);
        if (expiries.length) {
            const delay = Math.min(2147483647, Math.max(1, Math.min(...expiries) - now + 10));
            weatherTrafficPreviewExpiryTimer = setTimeout(repaint, delay);
        }
    }
    async function refresh() {
        if (!stillSelected()) return;
        const controller = new AbortController();
        weatherTrafficPreviewRequest = controller;
        const deadline = setTimeout(() => controller.abort(), 10000);
        const startedAt = performance.now();
        try {
            const response = await fetch(devicePath(device.deviceId) + '/local-info', {
                cache: 'no-store', signal: controller.signal,
            });
            if (!response.ok) throw new Error('The live preview could not be loaded.');
            const data = await response.json();
            if (!stillSelected()) return;
            snapshot = data;
            const serverDate = Date.parse(response.headers.get('Date'));
            clockOffset = Number.isFinite(serverDate) ? serverDate - startedAt : Date.now() - performance.now();
            status.textContent = 'Live preview for ' + deviceName(device) + '.';
        } catch {
            if (!stillSelected()) return;
            status.textContent = 'Could not refresh the live preview. Retrying shortly.';
        } finally {
            clearTimeout(deadline);
            if (weatherTrafficPreviewRequest === controller) weatherTrafficPreviewRequest = null;
            if (stillSelected()) {
                repaint();
                weatherTrafficPreviewTimer = setTimeout(refresh, 30000);
            }
        }
    }
    refresh();
}

function updateTextColorControls(item) {
    for (const { group, field, picker, reset } of textColorControls) {
        if (group.closest('[hidden]')) continue;
        const custom = item?.[field];
        reset.disabled = !custom;
        const target = previewScreen.querySelector(textColorTargets[field]);
        const channels = target && getComputedStyle(target).color.match(/\d+/g)?.slice(0, 3);
        const theme = channels ? '#' + channels.map(channel => Number(channel).toString(16).padStart(2, '0')).join('') : '#ffffff';
        const color = custom || theme;
        if (picker.value !== color) picker.value = color;
    }
}

function renderInspector() {
    const item = selectedItem();
    const isBirthday = item?.kind === 'birthday';
    const isEvent = item?.kind === 'event';
    const isEmployee = item?.kind === 'employee';
    const isTextSlide = usesAnnouncementTemplate(item);
    $('item-settings').hidden = !item;
    $('announcement-fields').hidden = !isTextSlide;
    $('announcement-message-field').hidden = item?.kind !== 'announcement';
    $('announcement-title-size-field').hidden = item?.kind !== 'announcement';
    $('birthday-fields').hidden = !isBirthday;
    $('event-fields').hidden = !isEvent;
    $('employee-fields').hidden = !isEmployee;
    $('background-fields').hidden = !isTextSlide;
    $('weather-traffic-fields').hidden = item?.kind !== 'weather-traffic';
    $('calendar-fields').hidden = item?.kind !== 'room-calendar';
    if (item?.kind === 'room-calendar') renderCalendarSources();
    if (item?.kind === 'weather-traffic') updateWeatherTrafficPreviewPlayers();
    $('webpage-fields').hidden = item?.kind !== 'webpage';
    $('webpage-url-field').hidden = item?.kind !== 'webpage' || !!item.assetId;
    $('item-webpage-title').value = item?.kind === 'webpage' ? item.title ?? '' : '';
    $('item-website-url').value = item?.websiteUrl ?? '';
    $('replace-fields').hidden = item?.kind !== 'image' && item?.kind !== 'video' && !(item?.kind === 'webpage' && item.assetId);
    $('duration-field').hidden = !item || item.kind === 'video';
    announcementTemplateInput.querySelector('option[value="eltra-welcome"]').disabled = item?.kind !== 'announcement';
    announcementTemplateInput.value = announcementTemplateId(item);
    $('item-title-label').textContent = {
        birthday: 'Birthday slide title (optional)',
        event: 'Event title',
        employee: 'Employee name or headline',
    }[item?.kind] ?? 'Announcement title';
    $('item-title').value = item?.title ?? '';
    $('item-title').placeholder = isBirthday ? 'Use the current month' : '';
    $('item-message').value = item?.message ?? '';
    $('hide-announcement-label').checked = item?.hideAnnouncementLabel ?? (announcementTemplateId(item) === 'eltra-welcome');
    $('item-title-position').value = item?.titlePosition ?? '';
    $('item-title-scale').value = item?.titleScale ?? 100;
    $('item-message-scale').value = item?.messageScale ?? 100;
    $('item-duration').value = item?.seconds ?? slideDuration(item);
    $('item-media-name').textContent = assetFor(item?.assetId)?.name ?? '';
    $('background-heading').textContent = isEmployee ? 'Employee portrait' : 'Background image';
    $('background-name').textContent = assetFor(item?.backgroundAssetId)?.name ?? (isEmployee ? 'No portrait selected' : 'Default background');
    $('choose-background').textContent = isEmployee ? 'Choose portrait' : 'Choose background';
    $('clear-background').textContent = isEmployee ? 'Remove portrait' : 'Use default';
    $('clear-background').hidden = !item?.backgroundAssetId;
    if (isEvent) {
        $('event-date').value = item.eventDate ?? '';
        $('event-time').value = item.eventTime ?? '';
        $('event-location').value = item.eventLocation ?? '';
        $('event-message').value = item.message ?? '';
        $('event-details-scale').value = item.messageScale ?? 100;
    }
    if (isEmployee) {
        $('employee-story').value = item.message ?? '';
        $('employee-story-scale').value = item.messageScale ?? 100;
        $('employee-photo-side').value = item.employeePhotoSide ?? 'left';
        $('employee-photo-position').value = item.employeePhotoPosition ?? 'center';
        $('employee-scroll').checked = item.employeeScroll !== false;
    }
    if (isBirthday) {
        birthdayHighlightInput.value = item.birthdayHighlightColor || defaultBirthdayHighlight;
        $('birthday-text-scale').value = item.birthdayTextScale ?? 100;
        $('birthday-centered').checked = item.birthdayCentered === true;
        renderBirthdayRows(item);
    } else {
        birthdayRows.replaceChildren();
    }
    renderPreview();
}

function twoDigits(value) {
    return String(value).padStart(2, '0');
}

function renderBirthdayRows(item) {
    const birthdays = item.birthdays ?? [];
    addBirthdayRow.disabled = birthdays.length >= birthdayRowLimit;
    birthdayRows.replaceChildren(...birthdays.map((entry, index) => {
        const row = document.createElement('li');
        row.className = 'birthday-row';
        const label = 'Birthday ' + (index + 1) + ' ';
        const name = document.createElement('input');
        name.type = 'text';
        name.maxLength = 80;
        name.placeholder = 'Name';
        name.setAttribute('aria-label', label + 'name');
        name.value = entry.name ?? '';

        const month = document.createElement('select');
        month.setAttribute('aria-label', label + 'month');
        month.replaceChildren(new Option('Month', ''), ...birthdayMonths.map((title, i) => new Option(title, twoDigits(i + 1))));
        const day = document.createElement('select');
        day.setAttribute('aria-label', label + 'day');
        const [initialMonth, initialDay] = (entry.date ?? '').split('-');
        month.value = initialMonth;

        function updateDays(value) {
            const days = birthdayDaysPerMonth[Number(month.value) - 1] || 31;
            day.replaceChildren(new Option('Day', ''), ...Array.from({ length: days }, (_, i) => new Option(i + 1, twoDigits(i + 1))));
            day.value = Number(value) <= days ? value : '';
        }
        updateDays(initialDay || '');

        const updatePreview = () => {
            markDirty();
            renderPreview();
        };
        const updateDate = () => {
            entry.date = month.value + '-' + day.value;
            updatePreview();
        };
        name.addEventListener('input', () => {
            entry.name = name.value;
            updatePreview();
        });
        month.addEventListener('change', () => {
            updateDays(day.value);
            updateDate();
        });
        day.addEventListener('change', updateDate);

        const remove = document.createElement('button');
        remove.type = 'button';
        remove.className = 'button quiet compact remove';
        remove.textContent = 'Remove';
        remove.setAttribute('aria-label', 'Remove birthday ' + (index + 1));
        remove.addEventListener('click', () => {
            birthdays.splice(index, 1);
            renderBirthdayRows(item);
            (birthdayRows.children[index]?.querySelector('input') || addBirthdayRow).focus();
            updatePreview();
        });
        row.append(name, month, day, remove);
        return row;
    }));
}

function selectItem(id) {
    selectedId = id;
    renderSequence();
    renderInspector();
}

function showProject(value) {
    project = value;
    projectName.value = project.name;
    dirty = false;
    $('empty-project').hidden = true;
    $('project-workspace').hidden = false;
    setProjectView('editor');
    editorFeedback.textContent = '';
    editorError.textContent = '';
    selectItem(project.items[0]?.id ?? null);
    updateProjectActions();
    renderProjects();
}

async function workspaceAction(action) {
    if (busy) {
        return;
    }
    busy = true;
    activityRevision++;
    updateProjectActions();
    renderProjects();
    editorError.textContent = '';
    try {
        await action();
    } catch (error) {
        if (project) {
            editorError.textContent = error.message;
        } else {
            $('empty-project-message').textContent = error.message;
        }
    } finally {
        busy = false;
        updateProjectActions();
        renderProjects();
    }
}

function canLeaveProject() {
    return !dirty || window.confirm('Leave this project without saving your changes?');
}

async function openProject(id) {
    if (id === project?.id || !canLeaveProject()) {
        return;
    }
    await workspaceAction(async () => showProject(await requestState(projectPath(id))));
}

async function deleteProject(id) {
    await requestState(projectPath(id), undefined, 'DELETE');
    projects = projects.filter(saved => saved.id !== id);
    project = null;
    selectedId = null;
    dirty = false;
    $('project-workspace').hidden = true;
    $('empty-project').hidden = false;
    $('empty-project-message').textContent = 'Project deleted. Choose or create a project for your next loop.';
    const next = projects.find(saved => saved.id === activeProjectId) ?? projects[0];
    if (next) {
        showProject(await requestState(projectPath(next.id)));
        editorFeedback.textContent = 'Project deleted.';
    }
}

function updateSummary(summary) {
    projects = summary.projects;
    activeProjectId = summary.activeProjectId;
    publishedVersion = summary.publishedVersion;
    publications = summary.publications ?? [];
    updateProjectActions();
    renderProjects();
}

function showPublished(published) {
    const liveProject = projects.find(saved => saved.id === activeProjectId);
    if (liveProject || published || !publishedVersion) {
        $('published-display').textContent = liveProject?.name ?? published?.displayName ?? 'Published loop';
    }
    const scope = publications.length ? 'default for other displays' : 'all displays';
    $('published-status').textContent = publishedVersion
        ? `Version ${publishedVersion} · ${scope}`
        : 'No loop published yet';
}

function showControllerAddress(address, resetInput = false) {
    const value = address ?? '';
    if (resetInput || addressInput.value === savedControllerAddress) {
        addressInput.value = value;
    }
    savedControllerAddress = value;
    for (const link of document.querySelectorAll('a[data-controller-path]')) {
        link.href = value + link.dataset.controllerPath;
    }
    showPairTvUrl();
    $('open-controller-address').hidden = !value;
    addressFields.disabled = false;
}

async function loadControllerAddress() {
    try {
        const { address, defaultLanguage } = await requestState('/api/player/controller-address');
        showControllerAddress(address, true);
        showPlayerLanguage(defaultLanguage);
    } catch (error) {
        addressError.textContent = 'Could not load the controller address. ' + error.message;
        languageError.textContent = 'Could not load the default player language. ' + error.message;
    }
}

$('controller-address-form').addEventListener('submit', async event => {
    event.preventDefault();
    activityRevision++;
    savingControllerAddress = true;
    addressFields.disabled = true;
    addressFeedback.textContent = 'Saving controller address…';
    addressError.textContent = '';
    try {
        const { address } = await requestState('/api/controller/address', { address: addressInput.value }, 'PUT');
        showControllerAddress(address, true);
        addressFeedback.textContent = address ? 'Controller address saved.' : 'Controller address cleared.';
    } catch (error) {
        addressFeedback.textContent = '';
        addressError.textContent = error.message;
    } finally {
        savingControllerAddress = false;
        addressFields.disabled = false;
    }
});

function showPlayerLanguage(value) {
    savedPlayerLanguage = value === 'nl' ? 'nl' : 'en';
    languageInput.value = savedPlayerLanguage;
    languageFields.disabled = false;
}

$('controller-language-form').addEventListener('submit', async event => {
    event.preventDefault();
    savingPlayerLanguage = true;
    languageFields.disabled = true;
    languageFeedback.textContent = 'Saving player language…';
    languageError.textContent = '';
    try {
        const { defaultLanguage } = await requestState('/api/controller/language', { defaultLanguage: languageInput.value }, 'PUT');
        showPlayerLanguage(defaultLanguage);
        languageFeedback.textContent = 'Default player language saved.';
    } catch (error) {
        languageFeedback.textContent = '';
        languageError.textContent = error.message;
    } finally {
        savingPlayerLanguage = false;
        languageFields.disabled = false;
    }
});

function showMediaStorage({ path, pendingPath }) {
    $('media-storage-current').textContent = path;
    $('media-storage-pending').textContent = pendingPath ?? '';
    $('media-storage-pending').hidden = !pendingPath;
    $('media-storage-pending-label').hidden = !pendingPath;
    savedMediaStoragePath = pendingPath ?? path ?? '';
    mediaStorageInput.value = savedMediaStoragePath;
    mediaStorageFields.disabled = false;
}

async function loadMediaStorage() {
    try {
        showMediaStorage(await requestState('/api/controller/media-storage'));
    } catch (error) {
        $('media-storage-current').textContent = 'Unavailable';
        $('media-storage-error').textContent = 'Could not load the media storage folder. ' + error.message;
    }
}

$('media-storage-form').addEventListener('submit', async event => {
    event.preventDefault();
    const feedback = $('media-storage-feedback');
    const errorOutput = $('media-storage-error');
    savingMediaStorage = true;
    mediaStorageFields.disabled = true;
    feedback.textContent = 'Saving media location…';
    errorOutput.textContent = '';
    try {
        const state = await requestState('/api/controller/media-storage', { path: mediaStorageInput.value.trim() || null }, 'PUT');
        showMediaStorage(state);
        feedback.textContent = state.pendingPath
            ? 'Media location saved. Restart the controller to apply it.'
            : 'The current media folder will stay in use.';
    } catch (error) {
        feedback.textContent = '';
        errorOutput.textContent = error.message;
    } finally {
        savingMediaStorage = false;
        mediaStorageFields.disabled = false;
    }
});

backupButton.addEventListener('click', async () => {
    const feedback = $('controller-backup-feedback');
    const errorOutput = $('controller-backup-error');
    backupButton.disabled = true;
    feedback.textContent = 'Preparing configuration backup…';
    errorOutput.textContent = '';
    try {
        const response = await fetch('/api/controller/backup', {
            cache: 'no-store',
            headers: { 'X-CastMeNow-Editor': '1' },
        });
        if (!response.ok) {
            const payload = await response.json().catch(() => null);
            throw new Error(payload?.error || 'The controller returned HTTP ' + response.status + '.');
        }
        const fileName = /filename="?([^";]+)"?/i.exec(response.headers.get('Content-Disposition') ?? '')?.[1];
        const url = URL.createObjectURL(await response.blob());
        const link = document.createElement('a');
        link.href = url;
        link.download = fileName || 'CastMeNow-configuration-backup.zip';
        document.body.append(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 1000);
        feedback.textContent = 'Configuration backup download started.';
    } catch (error) {
        feedback.textContent = '';
        errorOutput.textContent = error.message;
    } finally {
        backupButton.disabled = false;
    }
});

function hasUnsavedSettings() {
    return addressInput.value !== savedControllerAddress || mediaStorageInput.value !== savedMediaStoragePath
        || languageInput.value !== savedPlayerLanguage;
}

const shutdownDialog = $('shutdown-dialog');
const shutdownError = $('shutdown-error');
const shutdownCancel = $('cancel-shutdown');
const shutdownConfirm = $('confirm-shutdown');

async function loadControllerService() {
    try {
        const { canShutDown } = await requestState('/api/controller/service');
        $('controller-service').hidden = canShutDown !== true;
    } catch {
        // Leave service controls hidden when the capability is unavailable.
    }
}

$('shutdown-controller').addEventListener('click', () => {
    shutdownError.textContent = '';
    $('shutdown-unsaved').hidden = !hasUnsavedSettings();
    shutdownDialog.showModal();
});
shutdownCancel.addEventListener('click', () => shutdownDialog.close());
shutdownDialog.addEventListener('cancel', event => {
    if (shuttingDown) event.preventDefault();
});
$('shutdown-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (shuttingDown) return;
    if (savingControllerAddress || savingPlayerLanguage || savingMediaStorage || backupButton.disabled) {
        shutdownError.textContent = 'Wait for the current operation to finish, then try again.';
        return;
    }

    shuttingDown = true;
    activityRevision++;
    shutdownError.textContent = '';
    shutdownConfirm.textContent = 'Shutting down…';
    shutdownConfirm.disabled = true;
    shutdownCancel.disabled = true;
    try {
        await requestState('/api/controller/shutdown', undefined, 'POST');
        clearInterval(deliveryTimer);
        dirty = false;
        shutdownDialog.close();
        $('controller-header').hidden = true;
        $('controller-settings').hidden = true;
        const stopped = $('controller-stopped');
        stopped.hidden = false;
        stopped.focus();
    } catch (error) {
        shutdownError.textContent = 'Could not confirm shutdown. ' + error.message;
    } finally {
        shuttingDown = false;
        shutdownConfirm.textContent = 'Shut down controller';
        shutdownConfirm.disabled = false;
        shutdownCancel.disabled = false;
    }
});

function showDelivery({ published, player, devices: registered = [], controllerAddress }) {
    devices = registered;
    if (selectedItem()?.kind === 'weather-traffic' && updateWeatherTrafficPreviewPlayers()) renderPreview();
    showControllerAddress(controllerAddress);
    showPublished(published);
    renderPublishTargets(registered);
    const onlineCount = registered.filter(isOnline).length;
    let status = 'Awaiting player';
    if (registered.length) {
        status = onlineCount + ' of ' + registered.length + ' online';
    } else if (player?.lastSeenAt) {
        status = isOnline(player) ? 'Browser player online' : 'Browser player offline';
    }
    $('player-status').textContent = status;
    $('player-status').dataset.state = (registered.length ? onlineCount > 0 : player && isOnline(player))
        ? 'current'
        : 'waiting';
}

async function refreshDelivery() {
    if (refreshing || busy) {
        return;
    }
    refreshing = true;
    const revision = activityRevision;
    try {
        const [state, summary, loadedGroups] = await Promise.all([
            requestState('/api/controller'),
            requestState('/api/controller/projects'),
            requestState(groupsPath).catch(() => null),
        ]);
        if (revision === activityRevision) {
            if (loadedGroups) groups = loadedGroups;
            updateSummary(summary);
            showDelivery(state);
        }
    } catch {
        if (revision === activityRevision) {
            $('player-status').textContent = 'Controller unavailable';
            $('player-status').dataset.state = 'waiting';
        }
    } finally {
        refreshing = false;
    }
}

async function refreshRegisteredPlayers() {
    if (refreshing || deviceFields.disabled) return;
    refreshing = true;
    const revision = activityRevision;
    try {
        const [playerResult, groupResult] = await Promise.allSettled([
            requestState('/api/controller'),
            requestState(groupsPath),
        ]);
        if (revision !== activityRevision) return;

        const playerLoadError = $('players-load-error');
        if (playerResult.status === 'fulfilled') {
            const state = playerResult.value;
            publishedVersion = state.published?.version ?? 0;
            devicePublications = new Map((state.devicePublications ?? []).map(item => [item.deviceId, item.version]));
            showControllerAddress(state.controllerAddress);
            showDevices(state.devices);
            playerLoadError.textContent = '';
        } else {
            playerLoadError.textContent = 'Could not load registered players. ' + playerResult.reason.message;
        }

        const groupLoadError = $('player-groups-load-error');
        if (groupResult.status === 'fulfilled') {
            showGroups(groupResult.value);
            groupLoadError.textContent = '';
        } else {
            if (!groupsReady) $('player-groups-empty').hidden = true;
            groupLoadError.textContent = 'Could not load player groups. ' + groupResult.reason.message;
        }
    } finally {
        refreshing = false;
    }
}

function validateProject() {
    if (!projectName.value.trim()) {
        throw new Error('Give the project a name before saving.');
    }
    for (const item of project.items) {
        if (item.kind === 'webpage' && !item.assetId) {
            try {
                validateWebsiteUrl(item.websiteUrl);
            } catch (error) {
                selectItem(item.id);
                throw error;
            }
        }
        if (item.kind === 'announcement' && !item.title?.trim() && !item.message?.trim()) {
            selectItem(item.id);
            throw new Error('Enter an announcement title or message.');
        }
        if (item.kind === 'birthday') {
            const error = birthdayValidationError(item.birthdays ?? []);
            if (error) {
                selectItem(item.id);
                throw new Error(error);
            }
            const scale = item.birthdayTextScale;
            if (scale != null && (!Number.isInteger(scale) || scale < 50 || scale > 175)) {
                selectItem(item.id);
                throw new Error('Set birthday text size between 50% and 175%.');
            }
        }
        if (isExtraSlide(item)) {
            if (!item.title?.trim()) {
                selectItem(item.id);
                throw new Error(item.kind === 'event' ? 'Enter an event title.' : 'Enter an employee name or headline.');
            }
            if (item.kind === 'event' && !/^\d{4}-\d{2}-\d{2}$/.test(item.eventDate ?? '')) {
                selectItem(item.id);
                throw new Error('Choose an event date.');
            }
            const scale = item.messageScale;
            if (scale != null && (!Number.isInteger(scale) || scale < 90 || scale > 175)) {
                selectItem(item.id);
                throw new Error('Set the text size between 90% and 175%.');
            }
        }
        if (item.kind === 'announcement' && [item.titleScale, item.messageScale].some(scale =>
            scale != null && (!Number.isInteger(scale) || scale < 50 || scale > 175))) {
            selectItem(item.id);
            throw new Error('Set title and message sizes between 50% and 175%.');
        }
        if (item.kind !== 'video' && (!Number.isInteger(item.seconds) || item.seconds < 2 || item.seconds > 60)) {
            selectItem(item.id);
            throw new Error('Set the selected slide to 2–60 seconds.');
        }
    }
}

function birthdayValidationError(entries) {
    if (!entries.length || entries.length > birthdayRowLimit) {
        return 'Enter between 1 and ' + birthdayRowLimit + ' birthdays.';
    }
    const monthlyCounts = Array(12).fill(0);
    for (const [index, entry] of entries.entries()) {
        if (!entry.name?.trim() || entry.name.trim().length > 80) {
            return 'Enter a name of up to 80 characters for birthday ' + (index + 1) + '.';
        }
        const [month, day] = (entry.date ?? '').split('-').map(Number);
        if (!/^\d{2}-\d{2}$/.test(entry.date) || day < 1 || !(day <= birthdayDaysPerMonth[month - 1])) {
            return 'Choose a valid month and day for birthday ' + (index + 1) + '.';
        }
        if (++monthlyCounts[month - 1] > birthdayMonthLimit) {
            return 'Enter up to ' + birthdayMonthLimit + ' birthdays per month.';
        }
    }
    return '';
}

async function saveProject() {
    validateProject();
    const saved = await requestState(projectPath(), {
        name: projectName.value.trim(),
        items: project.items,
    }, 'PUT');
    project = saved;
    projectName.value = saved.name;
    const entry = projects.find(item => item.id === saved.id);
    if (entry) {
        entry.name = saved.name;
    }
    dirty = false;
    editorFeedback.textContent = 'Project saved.';
    updateProjectActions();
    renderSequence();
    renderInspector();
}

async function exportProject(format) {
    const name = projectName.value.trim() || project.name;
    editorFeedback.textContent = '';
    // Ask for the destination while the export button click still grants browser activation.
    const handle = await projectExportFiles.pick(format, name);
    if (handle === null) return;
    let savedToFile = handle !== undefined;

    editorFeedback.textContent = 'Preparing export…';
    try {
        if (format === 'scr') {
            const response = await fetch(projectPath() + '/export/screensaver', {
                method: 'POST',
                headers: { 'Content-Type': 'application/json', 'X-CastMeNow-Editor': '1' },
                body: JSON.stringify({ name, items: project.items }),
            });
            if (!response.ok) {
                const result = await response.json().catch(() => null);
                throw new Error(result?.error || result?.detail || 'The controller could not create the Windows screen saver.');
            }
            savedToFile = await projectExportFiles.saveScreenSaver(name, response, handle);
        } else {
            const playback = format === 'mp4';
            let playbackOptions;
            if (playback) {
                const { defaultLanguage } = await requestState('/api/player/controller-address');
                playbackOptions = { playback, now: new Date(), language: defaultLanguage };
            }
            const render = (surface, item) => {
                const asset = assetFor(item.assetId);
                if (item.kind === 'webpage') {
                    projectExport.renderWebpage(surface, item, asset?.name || item.websiteUrl);
                } else {
                    drawScreen(surface, item, asset, assetFor(item.backgroundAssetId), playbackOptions);
                }
                const title = item.title || asset?.name || kindLabel[item.kind];
                return playback ? { title, duration: item.seconds ?? slideDuration(item) } : title;
            };
            const progress = (slide, total) => {
                editorFeedback.textContent = `Exporting slide ${slide} of ${total}…`;
            };
            if (playback) {
                savedToFile = await projectVideoExport.create(name, handle, project.items, render, progress);
            } else {
                await projectExport.create(format, name, handle, project.items, render, progress);
            }
        }
    } catch (error) {
        editorFeedback.textContent = '';
        throw error;
    }
    editorFeedback.textContent = savedToFile
        ? 'Project saved to the selected file.'
        : 'Export sent to your browser’s downloads.';
}

function editSelected(field, value) {
    const item = selectedItem();
    if (item) {
        item[field] = value;
        markDirty();
        renderSequence();
        renderPreview(field !== 'seconds');
    }
}

function editTextScale(field, value) {
    editSelected(field, Number.isFinite(value) && value !== 100 ? value : null);
}

function insertItem(item, index) {
    project.items.splice(index, 0, { id: crypto.randomUUID(), ...item });
    markDirty();
    selectItem(project.items[index].id);
}

function validateWebsiteUrl(value) {
    let url;
    try {
        url = new URL(value?.trim());
    } catch {
        throw new Error('Enter a complete HTTP or HTTPS web address.');
    }
    if (!['http:', 'https:'].includes(url.protocol) || url.username || url.password) {
        throw new Error('Use an HTTP or HTTPS address without a username or password.');
    }
    return url.href;
}

function setProjectView(view, focus = false) {
    projectView = view;
    for (const [name, id] of [['editor', 'project-editor'], ['templates', 'project-templates']]) {
        const active = name === view;
        $(id + '-tab').setAttribute('aria-selected', String(active));
        $(id + '-tab').tabIndex = active ? 0 : -1;
        $(id + '-panel').hidden = !active;
    }
    if (view === 'templates') {
        stopWeatherTrafficPreview();
        stopCalendarPreview();
        for (const gallery of templateGalleries) gallery.refresh();
    } else if (project) renderPreview();
    if (focus) $('project-' + view + '-tab').focus();
}

function renderAnnouncementTemplates() {
    for (const [id, template] of announcementTemplates) {
        announcementTemplateInput.add(new Option(id ? template.name : 'Unbranded', id));
    }
    const options = {
        renderPreview: (screen, sample) => drawScreen(screen, sample),
        canAdd: () => Boolean(project) && !busy,
        onAdd: (entry, draft) => {
            announcementDialog.close();
            setProjectView('editor');
            if (entry.action === 'webpage') {
                $('add-webpage').click();
                return;
            }
            const index = project.items.indexOf(selectedItem());
            insertItem(draft, draft.announcementTemplate === 'eltra-welcome' ? 0 : index < 0 ? project.items.length : index + 1);
            const target = draft.kind === 'birthday' ? birthdayRows.querySelector('input')
                : draft.kind === 'room-calendar' ? $('item-calendar-source')
                    : draft.kind === 'weather-traffic' ? $('weather-traffic-preview-player')
                        : usesAnnouncementTemplate(draft) ? $('item-title') : $('item-duration');
            target?.focus();
        },
    };
    templateGalleries = [
        castTemplateLibrary.mount($('project-template-library'), options),
        castTemplateLibrary.mount($('announcement-choices'), options),
    ];
}

for (const view of ['editor', 'templates']) {
    const tab = $('project-' + view + '-tab');
    tab.addEventListener('click', () => setProjectView(view));
    tab.addEventListener('keydown', event => {
        if (!['ArrowLeft', 'ArrowRight', 'Home', 'End'].includes(event.key)) return;
        event.preventDefault();
        const target = event.key === 'Home' ? 'editor' : event.key === 'End' ? 'templates' : view === 'editor' ? 'templates' : 'editor';
        setProjectView(target, true);
    });
}

function renderCalendarSources() {
    const input = $('item-calendar-source');
    const selected = selectedItem()?.calendarSourceId || '';
    input.replaceChildren(new Option(calendarSources.length ? 'Choose a room calendar' : 'Add a calendar source in Settings first', ''),
        ...calendarSources.map(source => new Option(source.name, source.id)));
    if (selected && !calendarSources.some(source => source.id === selected)) {
        input.append(new Option('Calendar source unavailable', selected));
    }
    input.value = selected;
}

async function loadCalendarSources() {
    try {
        const [result, playerSettings] = await Promise.all([
            requestState('/api/controller/calendars'),
            requestState('/api/player/controller-address').catch(() => null),
        ]);
        if (playerSettings) savedPlayerLanguage = playerSettings.defaultLanguage === 'nl' ? 'nl' : 'en';
        calendarSources = result.sources || [];
        if (selectedItem()?.kind === 'room-calendar') renderCalendarSources();
    } catch {
        if (selectedItem()?.kind === 'room-calendar') $('calendar-preview-status').textContent = 'Could not load calendar sources. Check Calendar connections in Settings.';
    }
}

function stopCalendarPreview() {
    clearTimeout(calendarPreviewTimer);
    clearTimeout(calendarPreviewExpiryTimer);
    calendarPreviewRequest?.abort();
    calendarPreviewRequest = null;
}

function startCalendarPreview() {
    const sourceId = selectedItem()?.calendarSourceId;
    const surface = previewScreen.firstElementChild;
    const status = $('calendar-preview-status');
    if (!sourceId || !surface) {
        if (surface) calendarSlide.update(surface, null);
        status.textContent = 'Choose a room calendar. Add connections and calendar sources in Settings.';
        return;
    }
    let snapshot;
    let clockOffset = Date.now() - performance.now();
    const selected = () => surface.isConnected && projectView === 'editor'
        && selectedItem()?.kind === 'room-calendar' && selectedItem()?.calendarSourceId === sourceId;
    function repaint() {
        clearTimeout(calendarPreviewExpiryTimer);
        if (!selected()) return;
        const now = clockOffset + performance.now();
        calendarSlide.update(surface, snapshot, { language: savedPlayerLanguage, now });
        if (snapshot?.status === 'ready') {
            // Meeting boundaries and token/feed expiry can change room availability between polls.
            calendarPreviewExpiryTimer = setTimeout(repaint, 1000);
        }
    }
    async function refresh() {
        if (!selected()) return;
        const controller = new AbortController();
        calendarPreviewRequest = controller;
        const deadline = setTimeout(() => controller.abort(), 10000);
        const startedAt = performance.now();
        try {
            const response = await fetch('/api/controller/calendars/sources/' + encodeURIComponent(sourceId) + '/agenda', { cache: 'no-store', signal: controller.signal });
            if (!response.ok) throw new Error('Calendar preview unavailable.');
            const data = await response.json();
            if (!selected()) return;
            snapshot = data;
            const serverTime = Date.parse(data.serverNow);
            const headerTime = Date.parse(response.headers.get('Date'));
            clockOffset = Number.isFinite(serverTime) ? serverTime - startedAt
                : Number.isFinite(headerTime) ? headerTime - startedAt : Date.now() - performance.now();
            status.textContent = data.status === 'ready' ? 'Live calendar preview.' : data.message || 'Check this calendar connection in Settings.';
        } catch {
            if (!selected()) return;
            snapshot = { status: 'error', message: 'Could not refresh the calendar. Check the connection in Settings.' };
            status.textContent = snapshot.message;
        } finally {
            clearTimeout(deadline);
            if (calendarPreviewRequest === controller) calendarPreviewRequest = null;
            if (selected()) {
                repaint();
                calendarPreviewTimer = setTimeout(refresh, 30000);
            }
        }
    }
    status.textContent = 'Loading calendar preview…';
    refresh();
}

function appendLocalSlides() {
    const { items } = project;
    const localSlides = ['traffic', 'weather'].map(kind => items.find(item => item.kind === kind)
        ?? { id: crypto.randomUUID(), kind, seconds: localSlideDuration });
    const ordered = [...items.filter(item => !isLocalSlide(item.kind)), ...localSlides];
    if (items.length !== ordered.length || items.some((item, index) => item !== ordered[index])) {
        project.items = ordered;
        markDirty();
    }
    selectItem(localSlides[0].id);
}

function moveSelected(offset) {
    const index = project.items.findIndex(item => item.id === selectedId);
    const [item] = project.items.splice(index, 1);
    project.items.splice(index + offset, 0, item);
    markDirty();
    renderSequence();
    renderPreview(false);
}

function releaseMediaPreview() {
    pendingMedia = null;
    mediaPreview.replaceChildren();
    if (pendingObjectUrl) {
        URL.revokeObjectURL(pendingObjectUrl);
        pendingObjectUrl = null;
    }
}

function showMediaPreview() {
    $('insert-media').disabled = !pendingMedia;
    $('media-caption').textContent = pendingMedia ? pendingMedia.name : 'Preview at TV proportions.';
    const announcement = mediaMode === 'background' ? selectedItem() : null;
    if (pendingMedia && (announcement?.kind === 'birthday' || isExtraSlide(announcement) || announcementTemplateId(announcement))) {
        drawScreen(mediaPreview, announcement, null, pendingMedia);
    } else {
        drawScreen(mediaPreview, pendingMedia, pendingMedia);
    }
}

function showMediaDialog(mode) {
    mediaMode = mode;
    releaseMediaPreview();
    mediaForm.reset();
    $('media-error').textContent = '';
    const allowKind = mode === 'webpage' ? 'webpage' : mode === 'background' ? 'image' : mode === 'replace' ? selectedItem().kind : null;
    const library = project.media.filter(asset => allowKind ? asset.kind === allowKind : asset.kind !== 'webpage');
    $('media-dialog-heading').textContent = {
        insert: 'Add media',
        background: selectedItem()?.kind === 'employee' ? 'Choose employee portrait' : 'Choose background image',
        replace: 'Replace media',
        webpage: 'Import HTML page',
    }[mode];
    $('media-dialog-hint').textContent = mode === 'insert'
        ? 'Choose a file, check the preview, then select where it goes in the loop.'
        : 'Choose a file and check it in the preview.';
    $('media-file').accept = allowKind === 'image'
        ? imageAccept
        : allowKind === 'webpage' ? webpageAccept : allowKind === 'video' ? videoAccept : imageAccept + ',' + videoAccept;
    $('media-file-hint').textContent = allowKind === 'image'
        ? 'PNG, JPEG, GIF or WebP up to 5 MiB.'
        : allowKind === 'webpage' ? 'A UTF-8 HTML file up to 5 MiB. Include its images, CSS, and scripts in the file to play offline.'
            : allowKind === 'video' ? 'MP4 up to 100 MiB.' : 'Images up to 5 MiB or MP4 up to 100 MiB.';
    $('media-library-field').hidden = library.length === 0;
    $('media-library').replaceChildren(
        new Option('Select uploaded media', ''),
        ...library.map(asset => new Option(asset.name, asset.id))
    );

    $('media-position-field').hidden = mode !== 'insert' && mode !== 'webpage';
    $('media-position').replaceChildren(
        new Option('At the beginning', '0'),
        ...project.items.map((item, index) => new Option('After ' + (index + 1) + ' · ' + itemName(item), String(index + 1)))
    );
    const selectedIndex = project.items.indexOf(selectedItem());
    $('media-position').value = String(selectedIndex < 0 ? project.items.length : selectedIndex + 1);
    $('insert-media').textContent = {
        insert: 'Insert in loop',
        background: selectedItem()?.kind === 'employee' ? 'Use as portrait' : 'Use as background',
        replace: 'Replace media',
        webpage: 'Insert HTML page',
    }[mode];
    showMediaPreview();
    mediaDialog.showModal();
}

function getFileKind(file) {
    if (/\.html?$/i.test(file.name)) return 'webpage';
    if (imageTypes.includes(file.type) || (!file.type && /\.(png|jpe?g|gif|webp)$/i.test(file.name))) {
        return 'image';
    }
    if (file.type === 'video/mp4' || (!file.type && /\.mp4$/i.test(file.name))) {
        return 'video';
    }
    return null;
}

$('media-file').addEventListener('change', () => {
    releaseMediaPreview();
    $('media-library').value = '';
    $('media-error').textContent = '';
    const file = $('media-file').files[0];
    if (file) {
        const kind = getFileKind(file);
        const allowedKind = mediaMode === 'webpage' ? 'webpage' : mediaMode === 'background' ? 'image' : mediaMode === 'replace' ? selectedItem().kind : kind === 'webpage' ? null : kind;
        const maximum = (kind === 'video' ? 100 : 5) * 1024 * 1024;
        if (kind && kind === allowedKind && file.size > 0 && file.size <= maximum) {
            pendingObjectUrl = URL.createObjectURL(file);
            pendingMedia = { file, kind, name: file.name, url: pendingObjectUrl };
        } else {
            $('media-error').textContent = 'Choose a supported file within the size limit.';
        }
    }
    showMediaPreview();
});

$('media-library').addEventListener('change', () => {
    releaseMediaPreview();
    $('media-file').value = '';
    $('media-error').textContent = '';
    pendingMedia = assetFor($('media-library').value);
    showMediaPreview();
});

mediaForm.addEventListener('submit', async event => {
    event.preventDefault();
    if (!pendingMedia || mediaForm.inert) {
        return;
    }
    mediaForm.inert = true;
    $('insert-media').textContent = 'Adding media…';
    $('media-error').textContent = '';
    try {
        let asset = pendingMedia;
        if (asset.file) {
            const body = new FormData();
            body.set('file', asset.file);
            asset = await requestState(projectPath() + '/media', body);
            if (!assetFor(asset.id)) {
                project.media.push(asset);
            }
        }
        if (mediaMode === 'insert' || mediaMode === 'webpage') {
            const timing = asset.kind === 'webpage' ? { seconds: webpageDuration } : asset.kind === 'image' ? { seconds: defaultDuration } : {};
            insertItem({ kind: asset.kind, assetId: asset.id, ...timing }, Number($('media-position').value));
        } else {
            const field = mediaMode === 'background' ? 'backgroundAssetId' : 'assetId';
            selectedItem()[field] = asset.id;
            markDirty();
            renderSequence();
            renderInspector();
        }
        mediaDialog.close();
    } catch (error) {
        $('media-error').textContent = error.message;
        $('insert-media').textContent = 'Try again';
    } finally {
        mediaForm.inert = false;
    }
});

function showProjectNameDialog(source) {
    copySourceId = source?.id ?? null;
    newProjectForm.reset();
    newProjectError.textContent = '';
    newProjectName.removeAttribute('aria-invalid');
    $('new-project-heading').textContent = source ? 'Copy project' : 'New project';
    $('submit-project-name').textContent = source ? 'Create copy' : 'Create project';
    $('new-project-hint').textContent = source
        ? `Name the copy of “${source.name}”.${dirty ? ' Opening the copy will discard unsaved edits to this project.' : ''}`
        : 'Give this cycle a name so you can find it later.';
    newProjectDialog.showModal();
}

$('new-project').addEventListener('click', () => {
    if (canLeaveProject()) showProjectNameDialog();
});
$('copy-project').addEventListener('click', () => showProjectNameDialog(project));
$('cancel-project').addEventListener('click', () => newProjectDialog.close());
newProjectName.addEventListener('input', () => {
    newProjectError.textContent = '';
    newProjectName.removeAttribute('aria-invalid');
});

function showProjectNameError(message) {
    newProjectError.textContent = message;
    newProjectName.setAttribute('aria-invalid', 'true');
    newProjectName.focus();
}

newProjectForm.addEventListener('submit', async event => {
    event.preventDefault();
    const name = newProjectName.value.trim();
    if (!name) {
        showProjectNameError('Enter a project name.');
        return;
    }
    const copying = copySourceId !== null;
    const path = copying ? projectPath(copySourceId) + '/copy' : '/api/controller/projects';
    await workspaceAction(async () => {
        newProjectForm.inert = true;
        newProjectError.textContent = '';
        try {
            const created = await requestState(path, { name });
            projects.unshift({ id: created.id, name: created.name });
            showProject(created);
            if (copying) editorFeedback.textContent = 'Project copied.';
            newProjectDialog.close();
        } catch (error) {
            newProjectForm.inert = false;
            showProjectNameError(error.message);
        } finally {
            newProjectForm.inert = false;
        }
    });
});

newProjectDialog.addEventListener('cancel', event => {
    if (newProjectForm.inert) {
        event.preventDefault();
    }
});
mediaDialog.addEventListener('cancel', event => {
    if (mediaForm.inert) {
        event.preventDefault();
    }
});
mediaDialog.addEventListener('close', releaseMediaPreview);
$('cancel-media').addEventListener('click', () => mediaDialog.close());
$('add-media').addEventListener('click', () => showMediaDialog('insert'));
$('add-webpage').addEventListener('click', () => {
    $('webpage-form').reset();
    $('webpage-error').textContent = '';
    webpageDialog.showModal();
});
$('cancel-webpage').addEventListener('click', () => webpageDialog.close());
$('import-webpage').addEventListener('click', () => {
    webpageDialog.close();
    showMediaDialog('webpage');
});
$('webpage-form').addEventListener('submit', event => {
    event.preventDefault();
    try {
        const websiteUrl = validateWebsiteUrl($('webpage-url').value);
        const seconds = $('webpage-duration').valueAsNumber;
        if (!Number.isInteger(seconds) || seconds < 2 || seconds > 60) {
            throw new Error('Choose a duration between 2 and 60 seconds.');
        }
        const index = project.items.indexOf(selectedItem());
        insertItem({ kind: 'webpage', websiteUrl, title: $('webpage-title').value.trim() || null, seconds },
            index < 0 ? project.items.length : index + 1);
        webpageDialog.close();
    } catch (error) {
        $('webpage-error').textContent = error.message;
    }
});
$('item-webpage-title').addEventListener('input', event => editSelected('title', event.target.value));
$('item-website-url').addEventListener('change', event => editSelected('websiteUrl', event.target.value.trim()));
$('choose-background').addEventListener('click', () => showMediaDialog('background'));
$('replace-media').addEventListener('click', () => showMediaDialog('replace'));
$('clear-background').addEventListener('click', () => {
    selectedItem().backgroundAssetId = null;
    markDirty();
    renderInspector();
});
$('add-announcement').addEventListener('click', () => {
    for (const gallery of templateGalleries) gallery.refresh();
    announcementDialog.showModal();
    templateGalleries[1]?.focus();
});
$('cancel-announcement').addEventListener('click', () => announcementDialog.close());
$('add-local-slides').addEventListener('click', appendLocalSlides);
$('move-up').addEventListener('click', () => moveSelected(-1));
$('move-down').addEventListener('click', () => moveSelected(1));
$('remove-item').addEventListener('click', () => {
    const index = project.items.indexOf(selectedItem());
    project.items.splice(index, 1);
    markDirty();
    selectItem(project.items[Math.min(index, project.items.length - 1)]?.id ?? null);
});
$('fullscreen-preview').addEventListener('click', async () => {
    try {
        await previewScreen.requestFullscreen();
    } catch {
        editorError.textContent = 'Full-screen preview is unavailable in this browser.';
    }
});
document.addEventListener('fullscreenchange', () => {
    if (selectedItem()?.kind === 'employee') renderPreview();
});
projectName.addEventListener('input', markDirty);
announcementTemplateInput.addEventListener('change', event => {
    editSelected('announcementTemplate', event.target.value || null);
    $('hide-announcement-label').checked = selectedItem()?.hideAnnouncementLabel ?? (event.target.value === 'eltra-welcome');
});
$('hide-announcement-label').addEventListener('change', event => {
    const hiddenByDefault = announcementTemplateId(selectedItem()) === 'eltra-welcome';
    editSelected('hideAnnouncementLabel', event.target.checked === hiddenByDefault ? null : event.target.checked);
});
birthdayHighlightInput.addEventListener('input', event => editSelected('birthdayHighlightColor', event.target.value));
$('birthday-text-scale').addEventListener('input', event => editAnnouncementScale('birthdayTextScale', event.target.valueAsNumber));
$('birthday-centered').addEventListener('change', event => editSelected('birthdayCentered', event.target.checked || null));
addBirthdayRow.addEventListener('click', () => {
    const item = selectedItem();
    item.birthdays ??= [];
    item.birthdays.push({ name: '', date: '' });
    markDirty();
    renderBirthdayRows(item);
    renderPreview();
    birthdayRows.lastElementChild.querySelector('input').focus();
});
$('item-title').addEventListener('input', event => editSelected('title', event.target.value));
$('item-message').addEventListener('input', event => editSelected('message', event.target.value));
$('event-date').addEventListener('input', event => editSelected('eventDate', event.target.value || null));
$('event-time').addEventListener('input', event => editSelected('eventTime', event.target.value || null));
$('event-location').addEventListener('input', event => editSelected('eventLocation', event.target.value));
$('event-message').addEventListener('input', event => editSelected('message', event.target.value));
$('event-details-scale').addEventListener('input', event => editTextScale('messageScale', event.target.valueAsNumber));
$('employee-story').addEventListener('input', event => editSelected('message', event.target.value));
$('employee-story-scale').addEventListener('input', event => editTextScale('messageScale', event.target.valueAsNumber));
$('employee-photo-side').addEventListener('change', event => editSelected('employeePhotoSide', event.target.value));
$('employee-photo-position').addEventListener('change', event => editSelected('employeePhotoPosition', event.target.value));
$('employee-scroll').addEventListener('change', event => editSelected('employeeScroll', event.target.checked));
$('item-title-position').addEventListener('change', event => editSelected('titlePosition', event.target.value || null));
$('item-title-scale').addEventListener('input', event => editTextScale('titleScale', event.target.valueAsNumber));
$('item-message-scale').addEventListener('input', event => editTextScale('messageScale', event.target.valueAsNumber));
for (const { field, picker, reset } of textColorControls) {
    picker.addEventListener('input', () => editSelected(field, picker.value));
    reset.addEventListener('click', () => {
        editSelected(field, null);
        picker.focus();
    });
}
$('item-duration').addEventListener('input', event => editSelected('seconds', event.target.valueAsNumber));
$('weather-traffic-preview-player').addEventListener('change', () => renderPreview());
$('item-calendar-source').addEventListener('change', event => editSelected('calendarSourceId', event.target.value || null));
window.addEventListener('pagehide', () => { stopWeatherTrafficPreview(); stopCalendarPreview(); });
$('save-project').addEventListener('click', () => workspaceAction(saveProject));
const projectExportDialog = $('project-export-dialog');
$('export-project').addEventListener('click', () => projectExportDialog.showModal());
$('cancel-project-export').addEventListener('click', () => projectExportDialog.close());
for (const format of ['pdf', 'pptx', 'mp4', 'scr']) {
    $('export-project-' + format).addEventListener('click', () => {
        projectExportDialog.close();
        workspaceAction(() => exportProject(format));
    });
}
$('delete-project').addEventListener('click', () => {
    if (!project || isProjectPublished(project.id) || busy) return;
    const { id, name } = project;
    if (window.confirm('Delete “' + name + '”? This cannot be undone.')) {
        workspaceAction(() => deleteProject(id));
    }
});
publishTarget.addEventListener('change', updatePublishButton);
publishButton.addEventListener('click', () => {
    const destination = selectedPublishTarget();
    if (!destination) return;
    const replacesScoped = destination.body.targetType === 'all' && publications.length
        ? ' This replaces the publications for individual groups and players.' : '';
    if (!window.confirm(`Publish this project to ${destination.label}?${replacesScoped}`)) return;

    workspaceAction(async () => {
        if (dirty) {
            await saveProject();
        }
        const result = await requestState(projectPath() + '/publish', destination.body);
        if (result.targetType === 'all') {
            activeProjectId = result.projectId;
            publishedVersion = result.version;
            publications = [];
        } else {
            publications = publications.filter(entry => entry.targetType !== result.targetType || entry.targetId !== result.targetId);
            publications.push(result);
        }
        showPublished();
        editorFeedback.textContent = `Published version ${result.version} to ${destination.label}.`;
    });
});
window.addEventListener('beforeunload', event => {
    if ($('controller-stopped').hidden && (dirty || deviceEdits.size || deviceGroupEdits.size || hasUnsavedSettings())) {
        event.preventDefault();
        event.returnValue = '';
    }
});
function isOnline(device) {
    return Date.now() - Date.parse(device.lastSeenAt) < 30_000;
}

function deviceName(device) {
    return device.friendlyName || device.machineName;
}

function formatDimensions(width, height) {
    return width > 0 && height > 0 ? `${width} × ${height}` : 'Not reported';
}

function formatActiveResolution(device) {
    if (device.activeWidth > 0 && device.activeHeight > 0) {
        return `${formatDimensions(device.activeWidth, device.activeHeight)} px · Agent-reported active mode`;
    }

    const ratio = device.devicePixelRatio;
    if (device.screenWidth > 0 && device.screenHeight > 0 && ratio > 0) {
        const width = Math.round(device.screenWidth * ratio);
        const height = Math.round(device.screenHeight * ratio);
        if (width > 0 && height > 0) return `≈ ${formatDimensions(width, height)} px · Browser estimate`;
    }

    return 'No display mode or browser estimate available';
}

function showSelectedDevice() {
    const device = devices.find(item => item.deviceId === deviceSelect.value);
    if (!device) {
        return;
    }

    const values = deviceEdits.get(device.deviceId) ?? device;
    for (const [key, input] of Object.entries(deviceInputs)) {
        const value = key === 'rotationDegrees' ? (Number(values[key]) === 90 ? '90' : '0') : (values[key] ?? '');
        if (input.value !== value) {
            input.value = value;
        }
    }

    document.querySelector('#device-last-seen').textContent = device.lastSeenAt
        ? dateFormat.format(new Date(device.lastSeenAt))
        : 'Not reported';
    const online = isOnline(device);
    deviceOnline.textContent = online ? 'Online' : 'Offline';
    deviceOnline.dataset.state = online ? 'current' : 'waiting';
    const reported = device.version ? `Reported version ${device.version}` : 'Awaiting playback';
    const effectiveVersion = devicePublications.get(device.deviceId) ?? publishedVersion;
    document.querySelector('#device-version').textContent = effectiveVersion
        ? `${reported} · Published version ${effectiveVersion}`
        : reported;
    document.querySelector('#device-machine-name').textContent = device.machineName || 'Not reported';
    document.querySelector('#device-os').textContent = device.operatingSystem || 'Not reported';
    document.querySelector('#device-agent-version').textContent = device.agentVersion || 'Not reported';
    document.querySelector('#device-ip').textContent = device.ipAddress || 'Available after the next check-in';
    document.querySelector('#device-display-model').textContent = device.displayModel || 'No model reported by the agent';
    document.querySelector('#device-active-resolution').textContent = formatActiveResolution(device);
    document.querySelector('#device-screen').textContent = formatDimensions(device.screenWidth, device.screenHeight);
    document.querySelector('#device-viewport').textContent = formatDimensions(device.viewportWidth, device.viewportHeight);
    document.querySelector('#device-pixel-ratio').textContent = device.devicePixelRatio || 'Not reported';
    showSelectedDeviceGroup(device.deviceId);
}

function showDevices(values = []) {
    devices = values;
    if (selectedItem()?.kind === 'weather-traffic' && updateWeatherTrafficPreviewPlayers()) renderPreview();
    deviceDetails.hidden = devices.length === 0;
    deviceEmpty.hidden = !deviceDetails.hidden;
    const options = devices.map(device => [
        device.deviceId,
        `${deviceName(device)} · ${isOnline(device) ? 'Online' : 'Offline'}`,
    ]);
    const optionsKey = JSON.stringify(options);

    if (optionsKey !== deviceOptionsKey) {
        const previousSelection = deviceSelect.value;
        deviceSelect.replaceChildren(...options.map(([id, label]) => new Option(label, id)));
        if (options.some(([id]) => id === previousSelection)) {
            deviceSelect.value = previousSelection;
        }
        deviceOptionsKey = optionsKey;
    }

    showSelectedDevice();
}

function showSelectedDeviceGroup(id) {
    const assigned = groups.find(group => group.deviceIds.includes(id))?.id ?? '';
    const selected = deviceGroupEdits.get(id) ?? assigned;
    if (selected === assigned) deviceGroupEdits.delete(id);
    deviceGroup.value = selected;
    deviceGroup.disabled = !groupsReady || !groups.length;
    applyDeviceGroup.disabled = deviceGroup.disabled || selected === assigned;
}

function showGroups(values) {
    groups = values;
    groupsReady = true;
    newPlayerGroup.disabled = false;

    const key = JSON.stringify(groups);
    if (key !== groupListKey) {
        groupListKey = key;
        $('player-groups-list').replaceChildren(...groups.map(renderGroupRow));
        const empty = $('player-groups-empty');
        empty.textContent = 'No groups yet. Create a group, then assign players to it.';
        empty.hidden = groups.length > 0;
    }

    const options = groups.map(group => [group.id, group.name]);
    const optionsKey = JSON.stringify(options);
    if (optionsKey !== groupOptionsKey) {
        groupOptionsKey = optionsKey;
        deviceGroup.replaceChildren(new Option('Ungrouped', ''), ...options.map(([id, name]) => new Option(name, id)));
        for (const [id, groupId] of deviceGroupEdits) {
            if (groupId && !options.some(([group]) => group === groupId)) deviceGroupEdits.delete(id);
        }
    }
    if (deviceSelect.value) showSelectedDeviceGroup(deviceSelect.value);
}

function renderGroupRow(group) {
    const row = document.createElement('li');
    const details = document.createElement('div');
    const name = document.createElement('strong');
    const count = document.createElement('span');
    const actions = document.createElement('div');
    const rename = document.createElement('button');
    const remove = document.createElement('button');
    name.textContent = group.name;
    count.className = 'hint';
    count.textContent = group.deviceIds.length === 1 ? '1 player' : `${group.deviceIds.length} players`;
    details.append(name, count);
    actions.className = 'inline-actions';
    rename.type = remove.type = 'button';
    rename.className = 'button secondary compact';
    rename.textContent = 'Rename';
    rename.setAttribute('aria-label', 'Rename group ' + group.name);
    rename.setAttribute('aria-haspopup', 'dialog');
    rename.addEventListener('click', () => openPlayerGroup(group));
    remove.className = 'button danger compact';
    remove.textContent = 'Delete';
    remove.setAttribute('aria-label', 'Delete group ' + group.name);
    remove.addEventListener('click', () => removePlayerGroup(group));
    actions.append(rename, remove);
    row.append(details, actions);
    return row;
}

const pairTvDialog = $('pair-tv-dialog');
const pairTvCode = $('pair-tv-code');
const pairTvError = $('pair-tv-error');
const pairTvSubmit = $('submit-pair-tv');

function showPairTvUrl() {
    const link = $('pair-tv-url');
    link.textContent = link.href;
    const { hostname } = new URL(link.href);
    $('pair-tv-local-address').hidden = hostname !== 'localhost' && hostname !== '[::1]' && !hostname.startsWith('127.');
}

$('pair-tv').addEventListener('click', () => {
    showPairTvUrl();
    pairTvCode.value = '';
    pairTvError.textContent = '';
    $('pair-tv-feedback').textContent = '';
    pairTvDialog.showModal();
});
$('cancel-pair-tv').addEventListener('click', () => pairTvDialog.close());
$('pair-tv-form').addEventListener('submit', async event => {
    event.preventDefault();
    pairTvSubmit.disabled = true;
    pairTvError.textContent = '';
    try {
        await requestState('/api/controller/pair-tv', { code: pairTvCode.value });
        pairTvDialog.close();
        $('pair-tv-feedback').textContent = 'TV approved. It will appear here when it connects.';
    } catch (error) {
        pairTvError.textContent = error.message;
    } finally {
        pairTvSubmit.disabled = false;
    }
});

deviceSelect.addEventListener('change', () => {
    deviceFeedback.textContent = '';
    deviceError.textContent = '';
    showSelectedDevice();
});

deviceEditor.addEventListener('input', event => {
    if (event.target === deviceGroup) return;
    const values = Object.fromEntries(Object.entries(deviceInputs).map(([key, input]) => [key, input.value]));
    deviceEdits.set(deviceSelect.value, values);
    deviceFeedback.textContent = '';
    deviceError.textContent = '';
});

async function runDeviceAction(progress, action, feedback = deviceFeedback, errorOutput = deviceError) {
    if (deviceFields.disabled) return false;

    activityRevision++;
    deviceFields.disabled = true;
    deviceSelect.disabled = true;
    playerGroupControls.disabled = true;
    feedback.textContent = progress;
    errorOutput.textContent = '';

    try {
        feedback.textContent = await action();
        return true;
    } catch (error) {
        feedback.textContent = '';
        errorOutput.textContent = error.message;
        return false;
    } finally {
        deviceFields.disabled = false;
        deviceSelect.disabled = false;
        playerGroupControls.disabled = false;
    }
}

deviceEditor.addEventListener('submit', async event => {
    event.preventDefault();
    const id = deviceSelect.value;
    const payload = {
        friendlyName: deviceInputs.friendlyName.value.trim(),
        country: deviceInputs.country.value.trim().toUpperCase(),
        postalCode: deviceInputs.postalCode.value.trim(),
        rotationDegrees: Number(deviceInputs.rotationDegrees.value),
        notes: deviceInputs.notes.value.trim(),
    };

    await runDeviceAction('Saving player settings…', async () => {
        const updated = await requestState(devicePath(id), payload, 'PUT');
        deviceEdits.delete(id);
        showDevices(devices.map(device => device.deviceId === id ? updated : device));
        return 'Player settings saved.';
    });
});

$('remove-player').addEventListener('click', async () => {
    const device = devices.find(item => item.deviceId === deviceSelect.value);
    if (!device || deviceFields.disabled) return;

    const id = device.deviceId;
    const name = deviceName(device);
    const consequence = device.isTv
        ? 'This will unpair the TV from this controller.'
        : 'If the player is still running, it can register again.';
    if (!window.confirm(`Remove “${name}” from registered players? ${consequence}`)) return;

    const removed = await runDeviceAction('Removing player…', async () => {
        await requestState(devicePath(id), undefined, 'DELETE');
        deviceEdits.delete(id);
        deviceGroupEdits.delete(id);
        showDevices(devices.filter(item => item.deviceId !== id));
        if (groupsReady) {
            showGroups(groups.map(group => ({ ...group, deviceIds: group.deviceIds.filter(deviceId => deviceId !== id) })));
        }
        return `Removed “${name}”.`;
    });
    if (removed) {
        (devices.length ? deviceSelect : $('pair-tv')).focus();
    }
});

deviceGroup.addEventListener('change', () => {
    const id = deviceSelect.value;
    deviceGroupEdits.set(id, deviceGroup.value);
    deviceFeedback.textContent = '';
    deviceError.textContent = '';
    showSelectedDeviceGroup(id);
});

applyDeviceGroup.addEventListener('click', () => {
    const id = deviceSelect.value;
    const selected = deviceGroup.value || null;
    const groupName = groups.find(group => group.id === selected)?.name;
    runDeviceAction('Saving player group…', async () => {
        await requestState(devicePath(id) + '/group', { groupId: selected }, 'PUT');
        deviceGroupEdits.delete(id);
        showGroups(groups.map(group => ({
            ...group,
            deviceIds: group.id === selected
                ? [...new Set([...group.deviceIds, id])]
                : group.deviceIds.filter(deviceId => deviceId !== id),
        })));
        return groupName ? `Player assigned to “${groupName}”.` : 'Player is now ungrouped.';
    });
});

const groupDialog = $('player-group-dialog');
const groupNameInput = $('player-group-name');
const groupSave = $('save-player-group');
const groupCancel = $('cancel-player-group');
const groupFormError = $('player-group-form-error');
let editingGroupId = null;

function openPlayerGroup(group) {
    if (playerGroupControls.disabled) return;
    editingGroupId = group?.id ?? null;
    $('player-group-dialog-heading').textContent = group ? 'Rename player group' : 'New player group';
    groupNameInput.value = group?.name ?? '';
    groupFormError.textContent = '';
    groupError.textContent = '';
    groupDialog.showModal();
}

async function removePlayerGroup(group) {
    if (!window.confirm(`Delete group “${group.name}”? Its players will become ungrouped and the group publication will be removed.`)) return;

    const removed = await runDeviceAction('Deleting group…', async () => {
        await requestState(playerGroupPath(group.id), undefined, 'DELETE');
        showGroups(groups.filter(item => item.id !== group.id));
        return `Deleted group “${group.name}”.`;
    }, groupFeedback, groupError);
    if (removed) newPlayerGroup.focus();
}

newPlayerGroup.addEventListener('click', () => openPlayerGroup());
groupCancel.addEventListener('click', () => groupDialog.close());
groupDialog.addEventListener('cancel', event => {
    if (groupSave.disabled) event.preventDefault();
});
$('player-group-form').addEventListener('submit', async event => {
    event.preventDefault();
    const name = groupNameInput.value.trim();
    if (!name) {
        groupFormError.textContent = 'Enter a group name.';
        groupNameInput.focus();
        return;
    }

    const id = editingGroupId;
    groupSave.disabled = groupCancel.disabled = groupNameInput.disabled = true;
    try {
        const saved = await runDeviceAction('Saving group…', async () => {
            const group = id
                ? await requestState(playerGroupPath(id), { name }, 'PUT')
                : await requestState(groupsPath, { name });
            showGroups(id ? groups.map(item => item.id === id ? group : item) : [...groups, group]);
            return id ? `Renamed group to “${group.name}”.` : `Created group “${group.name}”.`;
        }, groupFeedback, groupFormError);
        if (saved) {
            groupDialog.close();
            newPlayerGroup.focus();
        }
    } finally {
        groupSave.disabled = groupCancel.disabled = groupNameInput.disabled = false;
    }
});

async function initializeProjects() {
    renderAnnouncementTemplates();
    loadCalendarSources();
    try {
        await workspaceAction(async () => {
            const [state, summary, loadedGroups] = await Promise.all([
                requestState('/api/controller'),
                requestState('/api/controller/projects'),
                requestState(groupsPath).catch(() => null),
            ]);
            if (loadedGroups) groups = loadedGroups;
            updateSummary(summary);
            showDelivery(state);

            const initial = projects.find(saved => saved.id === activeProjectId) ?? projects[0];
            if (initial) {
                showProject(await requestState(projectPath(initial.id)));
            }
        });
    } finally {
        deliveryTimer = setInterval(refreshDelivery, 8000);
    }
}

function initializePage() {
    const pages = new Map([
        ['/', 'projects'],
        ['/players', 'players-page'],
        ['/downloads', 'downloads-page'],
        ['/settings', 'controller-settings'],
    ]);
    const pathname = location.pathname.replace(/\/+$/, '') || '/';
    const page = pages.has(pathname) ? pathname : '/';
    $(pages.get(page)).hidden = false;
    const activeLink = document.querySelector('.top-nav a[href="' + page + '"]');
    activeLink.setAttribute('aria-current', 'page');
    document.title = 'Cast.meNOW! · ' + activeLink.textContent;
    if (page === '/players') {
        refreshRegisteredPlayers();
        deliveryTimer = setInterval(refreshRegisteredPlayers, 8000);
    } else if (page === '/downloads') {
        loadControllerAddress();
    } else if (page === '/settings') {
        loadControllerAddress();
        loadMediaStorage();
        loadControllerService();
        castCalendarSettings.mount($('calendar-settings-panel'), { request: requestState });
    } else {
        initializeProjects();
    }
}

initializePage();
