(() => {
    const rootPath = '/api/controller/calendars';
    const providerNames = { microsoft: 'Microsoft 365', google: 'Google Calendar' };

    function node(tag, className = '', text) {
        const element = document.createElement(tag);
        element.className = className;
        if (text !== undefined) element.textContent = text;
        return element;
    }

    function field(form, label, name, { type = 'text', value = '', required = false, hint = '', maxLength = 500 } = {}) {
        const wrapper = node('label', '', label);
        const input = node('input');
        Object.assign(input, { name, type, value, required, maxLength });
        input.autocomplete = 'off';
        input.spellcheck = false;
        wrapper.append(input);
        if (hint) wrapper.append(node('span', 'hint', hint));
        form.append(wrapper);
        return input;
    }

    function mount(host, { request, onChange = () => {} }) {
        let overview = { connections: [], sources: [] };
        let loading;
        const status = node('p', 'hint');
        status.setAttribute('role', 'status');
        const error = node('p', 'error');
        error.setAttribute('role', 'alert');
        const providers = node('details');
        providers.append(node('summary', '', 'Connect a calendar account'));
        providers.append(node('p', 'hint', 'Register an application with your calendar provider first. These connections only read calendars your signed-in account may access. Use an account with permission to the room calendar.'));
        const providerGrid = node('div', 'calendar-settings-grid');
        providers.append(providerGrid);
        const providerForms = new Map();
        for (const [provider, name] of Object.entries(providerNames)) {
            const form = node('form', 'calendar-provider-form');
            form.append(node('h3', '', name));
            const connectionState = node('p', 'calendar-provider-state');
            form.append(connectionState);
            const clientId = field(form, 'Application client ID', 'clientId', { required: true, maxLength: 300 });
            const tenantId = provider === 'microsoft' ? field(form, 'Microsoft tenant ID', 'tenantId', { required: true, hint: 'Use the directory tenant that owns the room calendar.', maxLength: 100 }) : null;
            const redirectUri = field(form, 'Registered redirect address', 'redirectUri', { type: 'url', required: true, value: location.origin + rootPath + '/oauth/' + provider + '/callback', maxLength: 2048, hint: 'Register this exact address in the provider application.' });
            const clientSecret = field(form, 'Application client secret', 'clientSecret', { type: 'password', maxLength: 4096, hint: 'Leave blank to keep an existing secret. Stored values are never displayed.' });
            const actions = node('div', 'inline-actions');
            const save = node('button', 'button secondary', 'Save application');
            save.type = 'submit';
            const connect = node('button', 'button primary', 'Connect account');
            connect.type = 'button';
            const disconnect = node('button', 'button quiet', 'Disconnect');
            disconnect.type = 'button';
            const signIn = node('a', 'calendar-sign-in', 'Continue to provider sign-in');
            signIn.target = '_blank';
            signIn.rel = 'noopener noreferrer';
            signIn.hidden = true;
            actions.append(save, connect, disconnect);
            form.append(actions, signIn);
            providerGrid.append(form);
            providerForms.set(provider, { form, clientId, tenantId, redirectUri, clientSecret, connectionState, connect, disconnect });
            form.addEventListener('input', () => { form.dataset.dirty = 'true'; });
            form.addEventListener('submit', event => {
                event.preventDefault();
                act(form, async () => {
                    const edit = { clientId: clientId.value.trim(), redirectUri: redirectUri.value.trim() };
                    if (tenantId) edit.tenantId = tenantId.value.trim();
                    if (clientSecret.value) edit.clientSecret = clientSecret.value;
                    await request(rootPath + '/connections/' + provider, edit, 'PUT');
                    clientSecret.value = '';
                    delete form.dataset.dirty;
                    signIn.hidden = true;
                    await load();
                    status.textContent = name + ' application saved. Connect an account to read its calendars.';
                });
            });
            connect.addEventListener('click', () => act(form, async () => {
                const result = await request(rootPath + '/connections/' + provider + '/authorize', {}, 'POST');
                const url = new URL(result.authorizationUrl);
                const allowed = provider === 'microsoft' ? url.origin === 'https://login.microsoftonline.com' : url.origin === 'https://accounts.google.com';
                if (!allowed) throw new Error('The calendar provider returned an unsupported sign-in address.');
                signIn.href = url.href;
                signIn.hidden = false;
                status.textContent = 'Continue to ' + name + ' sign-in, then return to these settings.';
                signIn.focus();
            }));
            disconnect.addEventListener('click', () => {
                if (!confirm('Disconnect ' + name + '? Displays using this connection will show a disconnected notice.')) return;
                act(form, async () => {
                    await request(rootPath + '/connections/' + provider, undefined, 'DELETE');
                    signIn.hidden = true;
                    await load();
                    status.textContent = name + ' disconnected.';
                });
            });
        }

        const sources = node('details');
        sources.open = true;
        sources.append(node('summary', '', 'Room calendars'));
        sources.append(node('p', 'hint', 'Create a source for each room or agenda, then choose it in a Room calendar slide. Meeting titles are hidden unless you enable them; private events always remain private.'));
        const sourceList = node('ul', 'calendar-source-list');
        sourceList.setAttribute('aria-label', 'Configured room calendars');
        const noSources = node('p', 'hint', 'No calendar sources yet. Connect a provider and add a room below.');
        const sourceForm = node('form', 'calendar-source-form');
        let editingId = null;
        const formHeading = node('h3', '', 'Add room calendar');
        sourceForm.append(formHeading);
        const sourceName = field(sourceForm, 'Room or agenda name', 'name', { required: true, maxLength: 100 });
        const providerLabel = node('label', '', 'Calendar provider');
        const sourceProvider = node('select');
        sourceProvider.name = 'provider';
        sourceProvider.append(...Object.entries(providerNames).map(([id, name]) => new Option(name, id)));
        providerLabel.append(sourceProvider);
        sourceForm.append(providerLabel);
        const calendarId = field(sourceForm, 'Calendar ID or room email', 'calendarId', { required: true, hint: 'Microsoft 365: the room mailbox email. Google: the Calendar ID from calendar settings.', maxLength: 1024 });
        const timeZone = field(sourceForm, 'Display timezone', 'timeZone', { required: true, value: 'Europe/Amsterdam', hint: 'An IANA timezone such as Europe/Amsterdam or Europe/Berlin.', maxLength: 100 });
        const titlesLabel = node('label', 'calendar-check');
        const showTitles = node('input');
        showTitles.type = 'checkbox';
        showTitles.name = 'showTitles';
        titlesLabel.append(showTitles, node('span', '', 'Show meeting titles on the display. Private events are still shown only as busy.'));
        sourceForm.append(titlesLabel);
        const sourceActions = node('div', 'inline-actions');
        const saveSource = node('button', 'button secondary', 'Add room calendar');
        saveSource.type = 'submit';
        const cancel = node('button', 'button quiet', 'Cancel editing');
        cancel.type = 'button';
        cancel.hidden = true;
        sourceActions.append(saveSource, cancel);
        sourceForm.append(sourceActions);
        sources.append(sourceList, noSources, sourceForm);
        host.append(status, error, providers, sources);

        function resetSource() {
            editingId = null;
            sourceForm.reset();
            timeZone.value = 'Europe/Amsterdam';
            formHeading.textContent = 'Add room calendar';
            saveSource.textContent = 'Add room calendar';
            cancel.hidden = true;
        }
        cancel.addEventListener('click', resetSource);
        sourceForm.addEventListener('submit', event => {
            event.preventDefault();
            act(sourceForm, async () => {
                const edit = { name: sourceName.value.trim(), provider: sourceProvider.value, calendarId: calendarId.value.trim(), timeZone: timeZone.value.trim(), showTitles: showTitles.checked };
                await request(rootPath + '/sources' + (editingId ? '/' + encodeURIComponent(editingId) : ''), edit, editingId ? 'PUT' : 'POST');
                resetSource();
                await load();
                status.textContent = 'Room calendar saved. Choose it in a Room calendar slide.';
            });
        });

        async function act(surface, action) {
            if (surface.inert) return;
            surface.inert = true;
            error.textContent = '';
            status.textContent = '';
            try { await action(); }
            catch (failure) { error.textContent = failure.message; }
            finally { surface.inert = false; }
        }

        function render() {
            const available = overview.storageAvailable !== false;
            status.textContent = available ? 'Calendar connections use read-only access. Authentication details stay on the controller.' : overview.storageMessage || 'Secure calendar storage is unavailable on this controller.';
            for (const [provider, fields] of providerForms) {
                const state = overview.connections?.find(entry => entry.provider === provider);
                if (fields.form.dataset.dirty !== 'true') {
                    fields.clientId.value = state?.clientId || '';
                    if (fields.tenantId) fields.tenantId.value = state?.tenantId || '';
                    fields.redirectUri.value = state?.redirectUri || location.origin + rootPath + '/oauth/' + provider + '/callback';
                    fields.clientSecret.value = '';
                }
                fields.clientSecret.placeholder = state?.hasClientSecret ? 'Stored secret (leave blank to keep)' : '';
                fields.connectionState.textContent = state?.connected ? 'Connected' : state?.configured ? 'Application saved · account not connected' : 'Application setup required';
                fields.connectionState.dataset.connected = String(state?.connected === true);
                fields.connect.disabled = !available || !state?.configured;
                fields.disconnect.disabled = !state?.connected;
                fields.form.querySelector('button[type="submit"]').disabled = !available;
            }
            saveSource.disabled = !available;
            noSources.hidden = overview.sources.length > 0;
            sourceList.replaceChildren(...overview.sources.map(source => {
                const row = node('li');
                const copy = node('span');
                copy.append(node('strong', '', source.name), node('span', 'hint', providerNames[source.provider] + ' · ' + source.timeZone));
                const actions = node('div', 'inline-actions');
                const edit = node('button', 'button quiet compact', 'Edit');
                edit.type = 'button';
                edit.setAttribute('aria-label', 'Edit ' + source.name);
                edit.addEventListener('click', () => {
                    editingId = source.id;
                    sourceName.value = source.name;
                    sourceProvider.value = source.provider;
                    calendarId.value = source.calendarId;
                    timeZone.value = source.timeZone;
                    showTitles.checked = source.showTitles === true;
                    formHeading.textContent = 'Edit room calendar';
                    saveSource.textContent = 'Save room calendar';
                    cancel.hidden = false;
                    sourceName.focus();
                });
                const remove = node('button', 'button quiet compact remove', 'Remove');
                remove.type = 'button';
                remove.setAttribute('aria-label', 'Remove ' + source.name);
                remove.addEventListener('click', () => {
                    if (!confirm('Remove ' + source.name + '? Slides that use it will need another source.')) return;
                    act(sourceForm, async () => {
                        await request(rootPath + '/sources/' + encodeURIComponent(source.id), undefined, 'DELETE');
                        if (editingId === source.id) resetSource();
                        await load();
                        status.textContent = 'Room calendar removed.';
                    });
                });
                actions.append(edit, remove);
                row.append(copy, actions);
                return row;
            }));
        }

        async function load() {
            if (loading) return loading;
            loading = request(rootPath).then(value => {
                overview = { ...value, connections: value.connections || [], sources: value.sources || [] };
                render();
                onChange(overview);
                return overview;
            }).catch(failure => { error.textContent = failure.message; }).finally(() => { loading = null; });
            return loading;
        }
        const focusRefresh = () => { if (!document.hidden && ![...providerForms.values()].some(fields => fields.form.dataset.dirty === 'true')) load(); };
        window.addEventListener('focus', focusRefresh);
        document.addEventListener('visibilitychange', focusRefresh);
        const callbackStatus = new URLSearchParams(location.search).get('calendar');
        if (callbackStatus) providers.open = true;
        load().then(() => {
            if (callbackStatus === 'connected') status.textContent = 'Calendar account connected. Add or select a room calendar below.';
            if (callbackStatus === 'failed') error.textContent = 'Calendar sign-in did not complete. Check the application settings and try connecting again.';
        });
        return { load };
    }

    window.castCalendarSettings = { mount };
})();
