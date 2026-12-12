(() => {
    const vendor = '/vendor/project-export/';
    const writers = { pdf: 'jspdf.umd.min.js', pptx: 'pptxgen.bundle.js' };
    const loaded = new Map();

    function load(path) {
        if (!loaded.has(path)) {
            const pending = new Promise((resolve, reject) => {
                const script = document.createElement('script');
                script.src = path;
                script.onload = resolve;
                script.onerror = () => {
                    script.remove();
                    reject(new Error('Could not load the project exporter.'));
                };
                document.head.append(script);
            }).catch(error => {
                loaded.delete(path);
                throw error;
            });
            loaded.set(path, pending);
        }
        return loaded.get(path);
    }

    async function freezeVideo(video) {
        if (video.readyState < 2) {
            const controller = new AbortController();
            const timeout = setTimeout(() => controller.abort(), 10000);
            try {
                await new Promise((resolve, reject) => {
                    const options = { once: true, signal: controller.signal };
                    const fail = () => reject(new Error('Could not export a still frame from the video.'));
                    video.addEventListener('loadeddata', resolve, options);
                    video.addEventListener('error', fail, options);
                    controller.signal.addEventListener('abort', fail, { once: true });
                    video.preload = 'auto';
                    video.load();
                });
            } finally {
                clearTimeout(timeout);
                controller.abort();
            }
        }
        const frame = document.createElement('canvas');
        frame.width = video.videoWidth;
        frame.height = video.videoHeight;
        frame.getContext('2d').drawImage(video, 0, 0);
        const image = document.createElement('img');
        image.alt = video.getAttribute('aria-label') || '';
        image.src = frame.toDataURL('image/jpeg', 0.94);
        video.replaceWith(image);
        video.removeAttribute('src');
        video.load();
    }

    function prepareSnapshot(surface) {
        const eltra = surface.querySelector('.announcement-template[data-template="eltra"]:not([data-welcome-motion])');
        if (eltra) {
            const circuits = document.createElement('img');
            circuits.className = 'announcement-template-image project-export-circuits';
            circuits.src = '/player/brands/eltra-circuits.svg';
            circuits.alt = '';
            eltra.prepend(circuits);
        }
    }

    function renderWebpage(surface, item, sourceLabel) {
        const title = item.title || sourceLabel || (item.websiteUrl ? 'Website' : 'Local HTML page');
        const reference = document.createElement('section');
        reference.className = 'webpage-export-reference';
        reference.style.cssText = 'position:absolute;inset:0;display:grid;align-content:center;gap:28px;padding:96px 128px;background:#111522;color:#f4f6fc;font-family:system-ui,sans-serif;overflow-wrap:anywhere;';
        const label = document.createElement('p');
        label.style.cssText = 'margin:0;color:#ffae55;font-size:26px;font-weight:700;';
        label.textContent = item.websiteUrl ? 'Website' : 'Local HTML page';
        const heading = document.createElement('h1');
        heading.style.cssText = 'margin:0;font-size:64px;line-height:1.15;max-height:222px;overflow:hidden;';
        heading.textContent = title;
        const source = document.createElement('p');
        source.style.cssText = 'margin:0;font-size:30px;line-height:1.4;max-height:168px;overflow:hidden;';
        source.textContent = item.websiteUrl || sourceLabel || 'Uploaded HTML';
        const explanation = document.createElement('p');
        explanation.style.cssText = 'margin:0;font-size:28px;line-height:1.4;color:#bec7d7;';
        explanation.textContent = 'This page plays in the Cast.meNOW! loop. This export includes a reference slide for the page.';
        reference.append(label, heading, source, explanation);
        surface.replaceChildren(reference);
        return title;
    }

    const loadSnapshots = () => load(vendor + 'html-to-image.js');

    async function snapshots(surface, title) {
        prepareSnapshot(surface);
        const video = surface.querySelector('video');
        if (video) await freezeVideo(video);
        await Promise.all(Array.from(surface.querySelectorAll('img'), image => image.decode()));

        const storyViewport = surface.querySelector('.employee-story');
        const story = storyViewport?.firstElementChild;
        const lineHeight = story ? parseFloat(getComputedStyle(story).lineHeight) : 0;
        const pageHeight = story ? Math.max(lineHeight, Math.floor(storyViewport.clientHeight / lineHeight) * lineHeight) : 0;
        const storyHeight = story?.offsetHeight || 0;
        const pages = story ? Math.max(1, Math.ceil(storyHeight / pageHeight)) : 1;
        if (pages > 1) storyViewport.style.maxHeight = `${pageHeight + 1}px`;
        const result = [];
        for (let page = 0; page < pages; page++) {
            if (page) story.style.transform = `translateY(${-page * pageHeight}px)`;
            const image = await htmlToImage.toJpeg(surface, {
                pixelRatio: 1,
                quality: 0.94,
                skipFonts: true,
            });
            result.push({ image, title: page ? `${title} (${page + 1}/${pages})` : title });
        }
        return result;
    }

    async function create(format, name, handle, items, render, progress) {
        const holder = document.createElement('div');
        holder.className = 'project-export-holder';
        holder.setAttribute('aria-hidden', 'true');
        const surface = document.createElement('div');
        surface.className = 'screen project-export-surface';
        holder.append(surface);
        document.body.append(holder);
        try {
            await Promise.all([
                loadSnapshots(),
                load(vendor + writers[format]),
            ]);
            const slides = [];
            for (const [index, item] of items.entries()) {
                progress(index + 1, items.length);
                const title = render(surface, item);
                if (item.kind === 'webpage' && !surface.querySelector('.webpage-export-reference')) renderWebpage(surface, item, title);
                slides.push(...await snapshots(surface, title));
            }
            await projectExportFiles.save(format, name, slides, handle);
        } finally {
            holder.remove();
        }
    }

    window.projectExport = { create, loadSnapshots, prepareSnapshot, renderWebpage };
})();
