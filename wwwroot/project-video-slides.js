(() => {
    const stageColor = '#06101c';
    const animatedImageTypes = ['image/gif', 'image/png', 'image/webp'];

    function snapshot(node, width = node.clientWidth, height = node.clientHeight) {
        return htmlToImage.toCanvas(node, {
            width, height, pixelRatio: 1, skipFonts: true,
            style: { position: 'relative', inset: 'auto', margin: '0', transform: 'none' },
        });
    }

    function mediaBox(surface, node) {
        const stage = surface.getBoundingClientRect();
        const box = node.getBoundingClientRect();
        const style = getComputedStyle(node);
        return {
            x: box.left - stage.left, y: box.top - stage.top, width: box.width, height: box.height,
            fit: style.objectFit, position: style.objectPosition.split(' ').map(parseFloat),
            filter: style.filter, background: style.backgroundColor,
        };
    }

    function paintImage(context, frame, box) {
        const xScale = box.width / frame.displayWidth;
        const yScale = box.height / frame.displayHeight;
        const scale = box.fit === 'cover' ? Math.max(xScale, yScale) : Math.min(xScale, yScale);
        const width = frame.displayWidth * scale;
        const height = frame.displayHeight * scale;
        const [horizontal, vertical] = box.position;
        context.save();
        context.beginPath();
        context.rect(box.x, box.y, box.width, box.height);
        context.clip();
        context.filter = box.filter;
        context.drawImage(frame, box.x + (box.width - width) * horizontal / 100,
            box.y + (box.height - height) * vertical / 100, width, height);
        context.restore();
    }

    async function openImage(node, box) {
        const url = node.currentSrc || node.src;
        // Controller-uploaded images may be animated. The built-in logos and illustrations are static.
        if (!new URL(url).pathname.startsWith('/api/controller/projects/')) return null;
        const response = await fetch(url);
        if (!response.ok) throw new Error('Could not read the project image.');
        const type = response.headers.get('Content-Type');
        if (!animatedImageTypes.includes(type)) return null;
        if (!window.ImageDecoder || !await ImageDecoder.isTypeSupported(type)) {
            throw new Error('This browser cannot export this image format.');
        }

        const decoder = new ImageDecoder({ type, data: await response.arrayBuffer(), preferAnimation: true });
        try {
            await decoder.tracks.ready;
            const { frameCount, repetitionCount } = decoder.tracks.selectedTrack;
            if (frameCount <= 1) {
                decoder.close();
                return null;
            }
            let frame;
            let frameEnd = 0;
            let index = 0;
            let repeats = 0;
            return {
                async draw(context, seconds) {
                    while (!frame || seconds >= frameEnd) {
                        if (index === frameCount) {
                            if (repeats >= repetitionCount) break;
                            index = 0;
                            repeats++;
                        }
                        frame?.close();
                        frame = (await decoder.decode({ frameIndex: index++ })).image;
                        // Browsers hold frames with missing or very short delays long enough to display them.
                        frameEnd += frame.duration > 10_000 ? frame.duration / 1_000_000 : 0.1;
                    }
                    paintImage(context, frame, box);
                },
                dispose() {
                    frame?.close();
                    decoder.close();
                },
            };
        } catch (error) {
            decoder.close();
            throw error;
        }
    }

    async function openVideo(library, url, box, loop = false) {
        const input = new library.Input({ formats: [library.MP4], source: new library.UrlSource(url) });
        try {
            const track = await input.getPrimaryVideoTrack();
            if (!track || !await track.canDecode()) throw new Error('This browser cannot decode the video codec.');
            const [start, duration] = await Promise.all([track.getFirstTimestamp(), input.computeDuration()]);
            if (!Number.isFinite(duration) || duration <= 0) throw new Error('Could not determine the video duration.');
            const sink = new library.CanvasSink(track, {
                width: Math.round(box.width), height: Math.round(box.height),
                fit: box.fit, alpha: true, poolSize: 2,
            });
            let frames = sink.canvases(Math.max(start, 0));
            let next = (await frames.next()).value;
            if (!next) throw new Error('The video has no frames to export.');
            let current = next;
            let previousTime = 0;
            return {
                duration,
                async draw(context, seconds) {
                    const time = loop ? seconds % duration : seconds;
                    if (time < previousTime) {
                        await frames.return();
                        frames = sink.canvases(Math.max(start, 0));
                        next = (await frames.next()).value;
                        current = next;
                    }
                    while (next && next.timestamp <= time) {
                        current = next;
                        next = (await frames.next()).value;
                    }
                    context.drawImage(current.canvas, box.x, box.y, box.width, box.height);
                    previousTime = time;
                },
                dispose() {
                    input.dispose();
                },
            };
        } catch (error) {
            input.dispose();
            throw error;
        }
    }

    async function prepareStory(surface, root) {
        const duration = extraSlides.startStoryScroll(root);
        if (!duration) return null;
        const viewport = root.querySelector('.employee-story');
        const story = viewport.firstElementChild;
        const [animation] = story.getAnimations();
        animation.pause();
        animation.currentTime = 0;
        const { x, y, width, height } = mediaBox(surface, viewport);
        const initialTop = story.getBoundingClientRect().top;
        const still = await snapshot(story);
        story.style.visibility = 'hidden';
        return {
            duration,
            draw(context, seconds) {
                animation.currentTime = Math.min(seconds, duration) * 1000;
                const offset = story.getBoundingClientRect().top - initialTop;
                context.save();
                context.beginPath();
                context.rect(x, y, width, height);
                context.clip();
                context.drawImage(still, x, y + offset);
                context.restore();
            },
        };
    }

    function prepareCelebration(root) {
        const celebration = root.querySelector('.birthday-confetti');
        const animations = celebration?.getAnimations({ subtree: true }) ?? [];
        if (!animations.length) return null;
        const end = Math.max(...animations.map(animation => animation.effect.getComputedTiming().endTime));
        for (const animation of animations) {
            animation.pause();
            animation.currentTime = 0;
        }
        celebration.style.visibility = 'hidden';
        return {
            async draw(context, seconds) {
                const time = seconds * 1000;
                if (time >= end) return;
                for (const animation of animations) animation.currentTime = time;
                celebration.style.visibility = 'visible';
                try {
                    context.drawImage(await snapshot(celebration), 0, 0);
                } finally {
                    celebration.style.visibility = 'hidden';
                }
            },
        };
    }

    async function prepareLayers(surface, root, node) {
        node.style.visibility = 'hidden';
        surface.dataset.backgroundOnly = '';
        const children = [...root.children].map(child => [child, child.style.visibility]);
        for (const [child] of children) child.style.visibility = 'hidden';
        let background;
        try {
            background = await snapshot(surface);
        } finally {
            for (const [child, visibility] of children) child.style.visibility = visibility;
            delete surface.dataset.backgroundOnly;
        }
        surface.style.background = 'transparent';
        root.style.background = 'transparent';
        if (node.classList.contains('employee-photo')) node.parentElement.style.background = 'transparent';
        let foreground;
        try {
            foreground = await snapshot(surface);
        } finally {
            surface.style.removeProperty('background');
        }
        return { background, foreground };
    }

    async function create(render, library) {
        await projectExport.loadSnapshots();
        const holder = document.createElement('div');
        holder.className = 'project-export-holder';
        holder.setAttribute('aria-hidden', 'true');
        const surface = document.createElement('div');
        surface.className = 'screen project-video-surface';
        holder.append(surface);
        document.body.append(holder);

        async function prepare(item) {
            delete surface.dataset.videoSource;
            const { title, duration } = render(surface, item);
            if (item.kind === 'webpage' && !surface.querySelector('.webpage-export-reference')) projectExport.renderWebpage(surface, item, title);
            const stageBox = { x: 0, y: 0, width: surface.clientWidth, height: surface.clientHeight, fit: 'contain' };
            let media;
            try {
                if (item.kind === 'video') {
                    if (!surface.dataset.videoSource) throw new Error('Choose a video from this project’s media library.');
                    media = await openVideo(library, surface.dataset.videoSource, stageBox);
                    return {
                        duration: media.duration, dynamic: true,
                        async draw(context, seconds) {
                            context.fillStyle = stageColor;
                            context.fillRect(0, 0, stageBox.width, stageBox.height);
                            await media.draw(context, seconds);
                        },
                        dispose: media.dispose,
                    };
                }

                projectExport.prepareSnapshot(surface);
                const root = surface.firstElementChild;
                if (!root) throw new Error('Choose an image from this project’s media library.');
                const motion = surface.querySelector('[data-motion-source]');
                await Promise.all([...surface.querySelectorAll('img')].filter(image => image !== motion).map(image => image.decode()));
                const image = motion ?? surface.querySelector(':scope > img, .announcement-backdrop, .employee-photo, .announcement-template-image:not(.project-export-circuits)');
                const box = image ? mediaBox(surface, image) : null;
                if (motion) media = await openVideo(library, motion.dataset.motionSource, box, true);
                else if (image) media = await openImage(image, box);
                const story = item.kind === 'employee' ? await prepareStory(surface, root) : null;
                const celebration = item.kind === 'birthday' ? prepareCelebration(root) : null;
                const layers = media && root !== image ? await prepareLayers(surface, root, image) : null;
                const still = layers?.background ?? (media ? null : await snapshot(surface));
                return {
                    duration: Math.max(duration, story?.duration ?? 0),
                    dynamic: Boolean(media || story || celebration),
                    async draw(context, seconds) {
                        if (still) context.drawImage(still, 0, 0);
                        else {
                            context.fillStyle = stageColor;
                            context.fillRect(0, 0, stageBox.width, stageBox.height);
                        }
                        if (media) {
                            context.fillStyle = box.background;
                            context.fillRect(box.x, box.y, box.width, box.height);
                            await media.draw(context, seconds);
                        }
                        if (layers) context.drawImage(layers.foreground, 0, 0);
                        story?.draw(context, seconds);
                        await celebration?.draw(context, seconds);
                    },
                    dispose() {
                        media?.dispose();
                    },
                };
            } catch (error) {
                media?.dispose();
                throw new Error(`Could not render “${title}” for MP4. ${error.message}`, { cause: error });
            }
        }

        return { prepare, dispose: () => holder.remove() };
    }

    window.projectVideoSlides = { create };
})();
