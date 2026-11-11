(() => {
    const width = 1600;
    const height = 900;
    const frameRate = 30;
    const encoding = {
        codec: 'avc',
        bitrate: 5_000_000,
        keyFrameInterval: 2,
    };

    async function create(name, destination, items, render, progress) {
        if (!items.length) throw new Error('Add a slide before exporting this project.');
        if (!window.isSecureContext || !window.VideoEncoder) {
            throw new Error('Open the local controller in a current version of Edge or Chrome to export MP4.');
        }

        const media = await import('/vendor/project-export/mediabunny.mjs');
        if (!await media.canEncodeVideo(encoding.codec, { ...encoding, width, height })) {
            throw new Error('This browser cannot encode H.264 video for MP4. Try a current version of Edge or Chrome on the controller.');
        }

        const canvas = document.createElement('canvas');
        canvas.width = width;
        canvas.height = height;
        const context = canvas.getContext('2d', { alpha: false });
        if (!context) throw new Error('The browser could not start the MP4 renderer.');

        const renderer = await projectVideoSlides.create(render, media);
        let file;
        let output;
        try {
            file = await projectExportFiles.openWritable(destination);
            // Keep the file transactional. The muxer closes its target even when an export fails.
            const target = file
                ? new media.StreamTarget(new WritableStream({ write: chunk => file.write(chunk) }), { chunked: true })
                : new media.BufferTarget();
            output = new media.Output({
                format: new media.Mp4OutputFormat({ fastStart: file ? false : 'in-memory' }),
                target,
            });
            const source = new media.CanvasSource(canvas, encoding);
            output.addVideoTrack(source);
            output.setMetadataTags({ title: name });
            await output.start();

            let start = 0;
            for (const [index, item] of items.entries()) {
                progress(index + 1, items.length);
                const slide = await renderer.prepare(item);
                try {
                    const { duration, dynamic } = slide;
                    if (!Number.isFinite(duration) || duration <= 0) throw new Error('The slide has an invalid duration.');
                    const rate = dynamic ? frameRate : 1;
                    for (let frame = 0; frame < Math.ceil(duration * rate); frame++) {
                        const time = frame / rate;
                        const end = Math.min((frame + 1) / rate, duration);
                        if (dynamic || frame === 0) await slide.draw(context, time);
                        await source.add(start + time, end - time, frame === 0 ? { keyFrame: true } : undefined);
                    }
                    start += duration;
                } finally {
                    slide.dispose();
                }
            }

            await output.finalize();
            if (file) await file.close();
            else projectExportFiles.download('mp4', name, new Blob([target.buffer], { type: 'video/mp4' }));
            return Boolean(file);
        } catch (error) {
            if (output && output.state !== 'finalized') await output.cancel().catch(() => {});
            if (file) await file.abort().catch(() => {});
            throw error;
        } finally {
            renderer.dispose();
        }
    }

    window.projectVideoExport = { create };
})();
