(() => {
    const categories = ['All templates', 'Announcements', 'People & events', 'Live information', 'Web content'];
    const entries = [
        { id: 'announcement', name: 'Announcement', category: 'Announcements', summary: 'A clear headline and message for everyday updates.', requirement: 'Editable text', symbol: 'Aa', draft: { kind: 'announcement', title: '', message: '', seconds: 6 }, sample: { title: 'Team update', message: 'Example announcement. Replace this with your own message.' } },
        { id: 'eltra', name: 'Eltra announcement', category: 'Announcements', summary: 'The familiar Eltra machinery and circuit layout.', requirement: 'Editable text', symbol: 'Aa', draft: { kind: 'announcement', announcementTemplate: 'eltra', title: '', message: '', seconds: 6 }, sample: { title: 'Engineering update', message: 'Example announcement content.' } },
        { id: 'eltra-welcome', name: 'Eltra welcome', category: 'Announcements', summary: 'An animated welcome opener with an editable headline.', requirement: 'Bundled muted video', symbol: 'Aa', draft: { kind: 'announcement', announcementTemplate: 'eltra-welcome', title: 'Welcome to\nEltra Engineering', message: '', seconds: 10 } },
        { id: 'vanwees', name: 'Van Wees announcement', category: 'Announcements', summary: 'A machinery photo and plum headline layout.', requirement: 'Editable text', symbol: 'Aa', draft: { kind: 'announcement', announcementTemplate: 'vanwees', title: '', message: '', seconds: 6 }, sample: { title: 'UD and Crossply Technology', message: 'Example announcement content.' } },
        { id: 'birthday', name: 'Birthdays', category: 'People & events', summary: 'Monthly birthdays with a highlight for today.', requirement: 'Names and recurring dates', symbol: 'BD', draft: { kind: 'birthday', announcementTemplate: 'eltra', title: '', birthdays: [{ name: '', date: '' }], birthdayHighlightColor: '#dc4405', seconds: 12 } },
        { id: 'event', name: 'Special event', category: 'People & events', summary: 'Share an event date, time, location and details.', requirement: 'Event details', symbol: 'EV', draft: { kind: 'event', title: '', message: '', eventDate: '', seconds: 12 }, sample: { title: 'Team open day', eventTime: '14:00', eventLocation: 'Main workshop', message: 'Example event. Add your own date and details.' } },
        { id: 'employee', name: 'New employee', category: 'People & events', summary: 'Introduce a teammate with a portrait and story.', requirement: 'Name, story and optional portrait', symbol: 'NE', draft: { kind: 'employee', title: '', message: '', employeePhotoSide: 'left', employeePhotoPosition: 'center', employeeScroll: true, seconds: 20 }, sample: { title: 'Welcome, Alex!', message: 'Example introduction. Replace this with your teammate’s story.' } },
        { id: 'weather', name: 'Weather', category: 'Live information', summary: 'Local conditions and a forecast for the player location.', requirement: 'Player location and weather connection', symbol: 'W', draft: { kind: 'weather', seconds: 10 } },
        { id: 'traffic', name: 'Traffic', category: 'Live information', summary: 'Nearby traffic information for each display.', requirement: 'Player location and configured traffic feed', symbol: 'T', draft: { kind: 'traffic', seconds: 10 } },
        { id: 'weather-traffic', name: 'Weather & traffic', category: 'Live information', summary: 'Weather, selectable forecast days and nearby incidents together.', requirement: 'Player location and live feeds', symbol: 'W/T', draft: { kind: 'weather-traffic', seconds: 30 } },
        { id: 'room-calendar', name: 'Room calendar', category: 'Live information', summary: 'Room availability and upcoming meetings from Microsoft 365 or Google Calendar.', requirement: 'Connected calendar source in Settings', symbol: 'CAL', draft: { kind: 'room-calendar', calendarSourceId: null, seconds: 30 } },
        { id: 'webpage', name: 'Webpage', category: 'Web content', summary: 'Rotate an online page or import a self-contained HTML file.', requirement: 'A page that permits embedded display', symbol: 'WEB', action: 'webpage', draft: { kind: 'webpage', seconds: 30 } },
    ];
    const capabilities = {
        birthday: 'birthdaySlides', event: 'eventEmployeeSlides', employee: 'eventEmployeeSlides',
        weather: 'localSlides', traffic: 'localSlides', 'weather-traffic': 'weatherTrafficSlides',
        'room-calendar': 'calendarSlides', webpage: 'webpageSlides',
    };
    for (const entry of entries) {
        const live = entry.category === 'Live information';
        entry.requiredCapabilities = capabilities[entry.draft.kind] ? [capabilities[entry.draft.kind]] : [];
        entry.offline = live ? 'connection-notice' : entry.draft.kind === 'webpage' ? 'self-contained-html' : 'supported';
        entry.compatibility = live ? 'A connected player with support for this template is required.'
            : entry.draft.kind === 'webpage' ? 'Online pages need a connection. Imported HTML can play offline on supported installed players.'
                : 'Included content can play offline after an installed player downloads the loop.';
    }
    const byId = new Map(entries.map(entry => [entry.id, entry]));

    function createDraft(id) {
        const entry = byId.get(id);
        if (!entry) throw new Error('Choose a template from the library.');
        return structuredClone(entry.draft);
    }

    function createPreview(id) {
        const entry = byId.get(id);
        const item = { ...createDraft(id), ...structuredClone(entry.sample || {}) };
        if (id === 'birthday') {
            const date = new Date();
            item.birthdays = [{ name: 'Alex (example)', date: String(date.getMonth() + 1).padStart(2, '0') + '-' + String(date.getDate()).padStart(2, '0') }];
        }
        if (id === 'event') {
            const date = new Date();
            date.setDate(date.getDate() + 7);
            item.eventDate = [date.getFullYear(), String(date.getMonth() + 1).padStart(2, '0'), String(date.getDate()).padStart(2, '0')].join('-');
        }
        return item;
    }

    function element(tag, className, text) {
        const result = document.createElement(tag);
        result.className = className;
        if (text !== undefined) result.textContent = text;
        return result;
    }

    function mount(host, { renderPreview, onAdd, canAdd = () => true }) {
        let selected = 'announcement';
        host.classList.add('template-library');
        const controls = element('div', 'template-library-controls');
        const searchLabel = element('label', '', 'Find a template');
        const search = element('input', '');
        search.type = 'search';
        search.placeholder = 'Search templates';
        searchLabel.append(search);
        const categoryLabel = element('label', '', 'Category');
        const category = element('select', '');
        category.append(...categories.map(name => new Option(name, name)));
        categoryLabel.append(category);
        controls.append(searchLabel, categoryLabel);
        const layout = element('div', 'template-library-layout');
        const cards = element('ul', 'template-library-cards');
        cards.setAttribute('aria-label', 'Available templates');
        const empty = element('p', 'hint', 'No templates match your search.');
        empty.hidden = true;
        const list = element('div', 'template-library-list');
        list.append(cards, empty);
        const detail = element('section', 'template-library-detail');
        detail.setAttribute('aria-label', 'Selected template');
        const heading = element('h3', '');
        const description = element('p', 'hint');
        const preview = element('div', 'screen template-library-preview');
        preview.setAttribute('aria-hidden', 'true');
        const caption = element('p', 'hint template-library-caption', 'Layout preview · example content only');
        const requirement = element('p', 'template-library-requirement');
        const compatibility = element('p', 'hint');
        const button = element('button', 'button primary', 'Add to project');
        button.type = 'button';
        const projectHint = element('p', 'hint');
        detail.append(heading, description, preview, caption, requirement, compatibility, button, projectHint);
        layout.append(list, detail);
        host.replaceChildren(controls, layout);

        function drawDetail() {
            const entry = byId.get(selected);
            heading.textContent = entry.name;
            description.textContent = entry.summary;
            requirement.textContent = entry.requirement;
            compatibility.textContent = entry.compatibility;
            caption.textContent = entry.category === 'Live information'
                ? 'Layout preview · connect the required feed to show live information'
                : entry.action === 'webpage' ? 'Layout preview · choose your own page when adding'
                    : 'Layout preview · example content only';
            preview.replaceChildren();
            if (entry.action === 'webpage') preview.append(element('p', 'screen-empty', 'Your webpage fills this display.'));
            else renderPreview(preview, createPreview(selected));
            button.textContent = entry.action === 'webpage' ? 'Set up webpage' : 'Add to project';
            button.disabled = !canAdd();
            projectHint.textContent = canAdd() ? 'Adds a new draft slide. Save or publish when you are ready.' : 'Open or create a project to add this template.';
        }

        function drawCards() {
            const query = search.value.trim().toLocaleLowerCase();
            const visible = entries.filter(entry => (category.value === 'All templates' || entry.category === category.value)
                && [entry.name, entry.summary, entry.requirement].join(' ').toLocaleLowerCase().includes(query));
            if (visible.length && !visible.some(entry => entry.id === selected)) selected = visible[0].id;
            cards.replaceChildren(...visible.map(entry => {
                const row = element('li', '');
                const choice = element('button', 'template-library-card');
                choice.type = 'button';
                choice.setAttribute('aria-pressed', String(entry.id === selected));
                const symbol = element('span', 'template-library-symbol', entry.symbol);
                symbol.setAttribute('aria-hidden', 'true');
                const copy = element('span', 'template-library-card-copy');
                copy.append(element('strong', '', entry.name), element('span', 'hint', entry.summary));
                choice.append(symbol, copy);
                choice.addEventListener('click', () => {
                    selected = entry.id;
                    for (const candidate of cards.querySelectorAll('button')) candidate.setAttribute('aria-pressed', String(candidate === choice));
                    drawDetail();
                });
                row.append(choice);
                return row;
            }));
            empty.hidden = visible.length > 0;
            detail.hidden = visible.length === 0;
            if (visible.length) drawDetail();
        }

        button.addEventListener('click', () => {
            if (canAdd()) onAdd(byId.get(selected), createDraft(selected));
        });
        search.addEventListener('input', drawCards);
        category.addEventListener('change', drawCards);
        drawCards();
        return { refresh: drawDetail, focus: () => search.focus() };
    }

    window.castTemplateLibrary = { version: 1, entries: entries.map(({ sample, draft, ...metadata }) => ({ ...metadata, kind: draft.kind })), createDraft, createPreview, mount };
})();
