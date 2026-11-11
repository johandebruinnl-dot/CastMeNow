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
                slides.push(...await snapshots(surface, title));
            }
            await projectExportFiles.save(format, name, slides, handle);
        } finally {
            holder.remove();
        }
    }

    window.projectExport = { create, loadSnapshots, prepareSnapshot };
})();
