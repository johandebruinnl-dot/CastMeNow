const $ = id => document.getElementById(id);
const editorError = $('project-error');
const editorFeedback = $('project-feedback');
const projectName = $('project-name');
const newProjectDialog = $('project-dialog');
const mediaDialog = $('media-dialog');
const announcementDialog = $('announcement-dialog');
const announcementTemplateInput = $('item-announcement-template');
const newProjectForm = $('new-project-form');
const mediaForm = $('media-form');
const previewScreen = $('preview-screen');
const mediaPreview = $('media-preview');
const addressInput = $('controller-address');
const addressFields = $('controller-address-fields');
const addressFeedback = $('controller-address-feedback');
const addressError = $('controller-address-error');

const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeStyle: 'short' });
const kindLabel = { announcement: 'Announcement', image: 'Photo', video: 'Video', traffic: 'Traffic', weather: 'Weather' };
const announcementTemplates = new Map([
    ['', { name: 'Classic', description: 'Dark gradient with a simple text layout.' }],
    ['eltra', { name: 'Eltra', description: 'Industrial blue, orange accents, and an optional image.' }],
    ['vanwees', { name: 'Van Wees', description: 'White and plum, with a red rule and an optional image.' }],
]);
const imageTypes = ['image/png', 'image/jpeg', 'image/gif', 'image/webp'];
const imageAccept = 'image/png,image/jpeg,image/gif,image/webp,.png,.jpg,.jpeg,.gif,.webp';
const videoAccept = 'video/mp4,.mp4';
const defaultDuration = 6;
const localSlideDuration = 10;

let projects = [];
let project = null;
let activeProjectId = null;
let publishedVersion = 0;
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
let shuttingDown = false;
let deliveryTimer;

const deviceDetails = $('device-details');
const deviceEmpty = $('device-empty');
const deviceSelect = $('device-select');
const deviceEditor = $('device-editor');
const deviceFields = $('device-fields');
const deviceFeedback = $('device-feedback');
const deviceError = $('device-error');
const deviceOnline = $('device-online');
const deviceInputs = {
    friendlyName: $('device-name'),
    country: $('device-country'),
    postalCode: $('device-postal-code'),
    rotationDegrees: $('device-rotation'),
    notes: $('device-notes'),
};
let devices = [];
let deviceOptionsKey = '';
const deviceEdits = new Map();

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

function selectedItem() {
    return project?.items.find(item => item.id === selectedId);
}

function assetFor(id) {
    return project?.media.find(asset => asset.id === id);
}

function itemName(item) {
    if (item.kind === 'announcement') {
        return item.title?.trim() || 'Untitled announcement';
    }
    return assetFor(item.assetId)?.name || kindLabel[item.kind];
}

function itemTiming(item) {
    return item.kind === 'video' ? 'Plays to end' : (item.seconds ?? slideDuration(item)) + ' sec';
}

function announcementTemplateId(item) {
    return item?.kind === 'announcement' && announcementTemplates.has(item.announcementTemplate)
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
    return isLocalSlide(item?.kind) ? localSlideDuration : defaultDuration;
}

function renderProjects() {
    const key = JSON.stringify([projects.map(({ id, name }) => [id, name]), project?.id, activeProjectId, busy]);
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
            ? 'Published to all displays'
            : 'Saved project';
        if (saved.id === activeProjectId) {
            detail.className = 'project-live';
        }
        button.append(name, detail);
        button.addEventListener('click', () => openProject(saved.id));
        row.append(button);
        return row;
    }));
}

function updateProjectActions() {
    $('new-project').disabled = busy;
    $('project-workspace').inert = busy;
    $('save-project').disabled = busy || !dirty;
    $('publish-project').disabled = busy || !project?.items.length;
    $('project-state').textContent = dirty ? 'Unsaved changes' : 'Saved project';
    $('project-state').dataset.state = dirty ? 'unsaved' : 'saved';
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
        icon.textContent = { announcement: 'Aa', image: '▧', video: '▶', traffic: 'T', weather: 'W' }[item.kind];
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

function drawScreen(screen, item, asset, background) {
    screen.replaceChildren();
    if (!item) {
        const placeholder = document.createElement('p');
        placeholder.className = 'screen-empty';
        placeholder.textContent = screen === mediaPreview ? 'Choose media to preview it.' : 'Select an item from the loop.';
        screen.append(placeholder);
        return;
    }
    const localSlide = isLocalSlide(item.kind);
    if (item.kind === 'announcement' || localSlide) {
        const templateId = announcementTemplateId(item);
        const slide = document.createElement('div');
        slide.className = templateId ? 'announcement-template' : 'announcement-screen';
        if (templateId) {
            slide.dataset.template = templateId;
            slide.toggleAttribute('data-dense', (item.title?.length || 0) > 60 || (item.message?.length || 0) > 240);
        }
        if (background) {
            const image = document.createElement('img');
            image.src = background.url;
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
        eyebrow.textContent = localSlide ? 'Local update' : 'Announcement';
        heading.textContent = localSlide ? kindLabel[item.kind] : (item.title || (item.message ? '' : 'Your announcement'));
        message.textContent = localSlide ? 'Uses the country and postal code saved for each player.' : (item.message || '');
        copy.append(eyebrow, heading, message);
        slide.append(copy);
        if (templateId) {
            const logo = document.createElement('img');
            logo.className = 'announcement-template-logo';
            logo.src = '/player/brands/' + templateId + '.svg';
            logo.alt = announcementTemplates.get(templateId).name;
            slide.append(logo);
        }
        screen.append(slide);
        return;
    }
    if (!asset) {
        return;
    }
    if (item.kind === 'video') {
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
        drawScreen(previewScreen, item, assetFor(item?.assetId), assetFor(item?.backgroundAssetId));
    }
}

function renderInspector() {
    const item = selectedItem();
    const isAnnouncement = item?.kind === 'announcement';
    $('item-settings').hidden = !item;
    $('announcement-fields').hidden = !isAnnouncement;
    $('background-fields').hidden = !isAnnouncement;
    $('replace-fields').hidden = item?.kind !== 'image' && item?.kind !== 'video';
    $('duration-field').hidden = !item || item.kind === 'video';
    announcementTemplateInput.value = announcementTemplateId(item);
    $('item-title').value = item?.title ?? '';
    $('item-message').value = item?.message ?? '';
    $('item-duration').value = item?.seconds ?? slideDuration(item);
    $('item-media-name').textContent = assetFor(item?.assetId)?.name ?? '';
    $('background-name').textContent = assetFor(item?.backgroundAssetId)?.name ?? 'Default background';
    $('clear-background').hidden = !item?.backgroundAssetId;
    renderPreview();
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

function updateSummary(summary) {
    projects = summary.projects;
    activeProjectId = summary.activeProjectId;
    publishedVersion = summary.publishedVersion;
    renderProjects();
}

function showPublished(published) {
    const liveProject = projects.find(saved => saved.id === activeProjectId);
    if (liveProject || published) {
        $('published-display').textContent = liveProject?.name ?? published.displayName;
    }
    $('published-status').textContent = publishedVersion
        ? 'Version ' + publishedVersion + ' · all displays'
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
    $('open-controller-address').hidden = !value;
    addressFields.disabled = false;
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
    $('shutdown-unsaved').hidden = !dirty && !deviceEdits.size && addressInput.value === savedControllerAddress;
    shutdownDialog.showModal();
});
shutdownCancel.addEventListener('click', () => shutdownDialog.close());
shutdownDialog.addEventListener('cancel', event => {
    if (shuttingDown) event.preventDefault();
});
$('shutdown-form').addEventListener('submit', async event => {
    event.preventDefault();
    if (shuttingDown) return;
    if (busy || savingControllerAddress || deviceFields.disabled) {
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
        $('projects').hidden = true;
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
    showControllerAddress(controllerAddress);
    showPublished(published);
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
    if (refreshing || busy || deviceFields.disabled || savingControllerAddress || shuttingDown) {
        return;
    }
    refreshing = true;
    const revision = activityRevision;
    try {
        const [state, summary] = await Promise.all([
            requestState('/api/controller'),
            requestState('/api/controller/projects'),
        ]);
        if (revision === activityRevision) {
            updateSummary(summary);
            showDelivery(state);
            showDevices(state.devices);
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

function validateProject() {
    if (!projectName.value.trim()) {
        throw new Error('Give the project a name before saving.');
    }
    for (const item of project.items) {
        if (item.kind === 'announcement' && !item.title?.trim() && !item.message?.trim()) {
            selectItem(item.id);
            throw new Error('Enter an announcement title or message.');
        }
        if (item.kind !== 'video' && (!Number.isInteger(item.seconds) || item.seconds < 2 || item.seconds > 60)) {
            selectItem(item.id);
            throw new Error('Set the selected slide to 2–60 seconds.');
        }
    }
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

function editSelected(field, value) {
    const item = selectedItem();
    if (item) {
        item[field] = value;
        markDirty();
        renderSequence();
        renderPreview(field !== 'seconds');
    }
}

function insertItem(item, index) {
    project.items.splice(index, 0, { id: crypto.randomUUID(), ...item });
    markDirty();
    selectItem(project.items[index].id);
}

function renderAnnouncementTemplates() {
    for (const [id, template] of announcementTemplates) {
        announcementTemplateInput.add(new Option(template.name, id));

        const card = document.createElement('li');
        card.className = 'announcement-choice';
        const preview = document.createElement('div');
        preview.className = 'screen';
        preview.setAttribute('aria-hidden', 'true');
        drawScreen(preview, {
            kind: 'announcement',
            announcementTemplate: id,
            title: 'Team update',
            message: 'Join us on Friday at 14:00.',
        }, null, id ? { url: '/sample.svg' } : null);

        const button = document.createElement('button');
        button.type = 'button';
        button.className = 'announcement-choice-button';
        const name = document.createElement('strong');
        name.textContent = template.name;
        const description = document.createElement('span');
        description.className = 'hint';
        description.textContent = template.description;
        button.append(name, description);
        button.addEventListener('click', () => {
            const index = project.items.indexOf(selectedItem());
            insertItem({
                kind: 'announcement',
                announcementTemplate: id || null,
                title: '',
                message: '',
                seconds: defaultDuration,
            }, index + 1);
            announcementDialog.close();
            $('item-title').focus();
        });
        card.append(preview, button);
        $('announcement-choices').append(card);
    }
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
    if (pendingMedia && announcementTemplateId(announcement)) {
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
    const allowKind = mode === 'background' ? 'image' : mode === 'replace' ? selectedItem().kind : null;
    const library = project.media.filter(asset => !allowKind || asset.kind === allowKind);
    $('media-dialog-heading').textContent = {
        insert: 'Add media',
        background: 'Choose background image',
        replace: 'Replace media',
    }[mode];
    $('media-dialog-hint').textContent = mode === 'insert'
        ? 'Choose a file, check the preview, then select where it goes in the loop.'
        : 'Choose a file and check it in the preview.';
    $('media-file').accept = allowKind === 'image'
        ? imageAccept
        : allowKind === 'video' ? videoAccept : imageAccept + ',' + videoAccept;
    $('media-file-hint').textContent = allowKind === 'image'
        ? 'PNG, JPEG, GIF or WebP up to 5 MiB.'
        : allowKind === 'video' ? 'MP4 up to 100 MiB.' : 'Images up to 5 MiB or MP4 up to 100 MiB.';
    $('media-library-field').hidden = library.length === 0;
    $('media-library').replaceChildren(
        new Option('Select uploaded media', ''),
        ...library.map(asset => new Option(asset.name, asset.id))
    );

    $('media-position-field').hidden = mode !== 'insert';
    $('media-position').replaceChildren(
        new Option('At the beginning', '0'),
        ...project.items.map((item, index) => new Option('After ' + (index + 1) + ' · ' + itemName(item), String(index + 1)))
    );
    const selectedIndex = project.items.indexOf(selectedItem());
    $('media-position').value = String(selectedIndex < 0 ? project.items.length : selectedIndex + 1);
    $('insert-media').textContent = {
        insert: 'Insert in loop',
        background: 'Use as background',
        replace: 'Replace media',
    }[mode];
    showMediaPreview();
    mediaDialog.showModal();
}

function getFileKind(file) {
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
        const allowedKind = mediaMode === 'background' ? 'image' : mediaMode === 'replace' ? selectedItem().kind : kind;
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
        if (mediaMode === 'insert') {
            const timing = asset.kind === 'image' ? { seconds: defaultDuration } : {};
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

$('new-project').addEventListener('click', () => {
    if (canLeaveProject()) {
        newProjectForm.reset();
        $('new-project-error').textContent = '';
        newProjectDialog.showModal();
    }
});
$('cancel-project').addEventListener('click', () => newProjectDialog.close());
newProjectForm.addEventListener('submit', async event => {
    event.preventDefault();
    const name = $('new-project-name').value.trim();
    if (!name) {
        $('new-project-error').textContent = 'Enter a project name.';
        return;
    }
    await workspaceAction(async () => {
        newProjectForm.inert = true;
        try {
            const created = await requestState('/api/controller/projects', { name });
            projects.push({ id: created.id, name: created.name });
            showProject(created);
            newProjectDialog.close();
        } catch (error) {
            $('new-project-error').textContent = error.message;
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
$('choose-background').addEventListener('click', () => showMediaDialog('background'));
$('replace-media').addEventListener('click', () => showMediaDialog('replace'));
$('clear-background').addEventListener('click', () => {
    selectedItem().backgroundAssetId = null;
    markDirty();
    renderInspector();
});
renderAnnouncementTemplates();
$('add-announcement').addEventListener('click', () => announcementDialog.showModal());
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
projectName.addEventListener('input', markDirty);
announcementTemplateInput.addEventListener('change', event => editSelected('announcementTemplate', event.target.value || null));
$('item-title').addEventListener('input', event => editSelected('title', event.target.value));
$('item-message').addEventListener('input', event => editSelected('message', event.target.value));
$('item-duration').addEventListener('input', event => editSelected('seconds', event.target.valueAsNumber));
$('save-project').addEventListener('click', () => workspaceAction(saveProject));
$('publish-project').addEventListener('click', () => {
    if (!window.confirm('Publish this project to all displays?')) {
        return;
    }
    workspaceAction(async () => {
        if (dirty) {
            await saveProject();
        }
        const result = await requestState(projectPath() + '/publish', undefined, 'POST');
        activeProjectId = result.projectId;
        publishedVersion = result.version;
        editorFeedback.textContent = 'Published version ' + result.version + ' to all displays.';
        showPublished();
    });
});
window.addEventListener('beforeunload', event => {
    if (dirty) {
        event.preventDefault();
        event.returnValue = '';
    }
});
function isOnline(device) {
    return Date.now() - Date.parse(device.lastSeenAt) < 30_000;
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
    document.querySelector('#device-version').textContent = publishedVersion
        ? `${reported} · Published version ${publishedVersion}`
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
}

function showDevices(values = []) {
    devices = values;
    deviceDetails.hidden = devices.length === 0;
    deviceEmpty.hidden = !deviceDetails.hidden;
    const options = devices.map(device => [
        device.deviceId,
        `${device.friendlyName || device.machineName} · ${isOnline(device) ? 'Online' : 'Offline'}`,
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

const pairTvDialog = $('pair-tv-dialog');
const pairTvCode = $('pair-tv-code');
const pairTvError = $('pair-tv-error');
const pairTvSubmit = $('submit-pair-tv');

$('pair-tv').addEventListener('click', () => {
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

deviceEditor.addEventListener('input', () => {
    const values = Object.fromEntries(Object.entries(deviceInputs).map(([key, input]) => [key, input.value]));
    deviceEdits.set(deviceSelect.value, values);
    deviceFeedback.textContent = '';
    deviceError.textContent = '';
});

deviceEditor.addEventListener('submit', async (event) => {
    event.preventDefault();
    const id = deviceSelect.value;
    const payload = {
        friendlyName: deviceInputs.friendlyName.value.trim(),
        country: deviceInputs.country.value.trim().toUpperCase(),
        postalCode: deviceInputs.postalCode.value.trim(),
        rotationDegrees: Number(deviceInputs.rotationDegrees.value),
        notes: deviceInputs.notes.value.trim(),
    };

    activityRevision++;
    deviceFields.disabled = true;
    deviceSelect.disabled = true;
    deviceFeedback.textContent = 'Saving player settings…';
    deviceError.textContent = '';

    try {
        const updated = await requestState(`/api/controller/devices/${encodeURIComponent(id)}`, payload, 'PUT');
        deviceEdits.delete(id);
        showDevices(devices.map(device => device.deviceId === id ? updated : device));
        deviceFeedback.textContent = 'Player settings saved.';
    } catch (error) {
        deviceFeedback.textContent = '';
        deviceError.textContent = error.message;
    } finally {
        deviceFields.disabled = false;
        deviceSelect.disabled = false;
    }
});

async function initialize() {
    try {
        await workspaceAction(async () => {
            const [state, summary] = await Promise.all([
                requestState('/api/controller'),
                requestState('/api/controller/projects'),
            ]);
            updateSummary(summary);
            showDelivery(state);
            showDevices(state.devices);

            const initial = projects.find(saved => saved.id === activeProjectId) ?? projects[0];
            if (initial) {
                showProject(await requestState(projectPath(initial.id)));
            }
        });
    } finally {
        deliveryTimer = setInterval(refreshDelivery, 8000);
    }
}

initialize();
loadControllerService();
