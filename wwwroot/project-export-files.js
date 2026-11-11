(() => {
    const width = 960;
    const height = 540;
    const pointsPerInch = 72;
    const jpegPrefix = 'data:image/jpeg;base64,';
    const formats = {
        pdf: { description: 'PDF document', mime: 'application/pdf' },
        pptx: { description: 'PowerPoint presentation', mime: 'application/vnd.openxmlformats-officedocument.presentationml.presentation' },
        scr: { description: 'Windows screen saver', mime: 'application/octet-stream' },
        mp4: { description: 'MP4 video', mime: 'video/mp4' },
    };

    function metadataText(value) {
        return String(value ?? '').replace(/[\u0000-\u001f]/g, ' ').trim();
    }

    function downloadName(projectName, extension) {
        const stem = projectName.replace(/[<>:"/\\|?*\u0000-\u001f]/g, '_').replace(/[. ]+$/, '');
        const safeStem = /^(con|prn|aux|nul|com[1-9]|lpt[1-9])(?:\.|$)/i.test(stem) ? '_' + stem : stem;
        return (safeStem || 'Cast Me Now project') + '.' + extension;
    }

    async function pick(format, projectName) {
        const type = formats[format];
        if (!type) throw new Error('Choose a project export format.');
        if (typeof window.showSaveFilePicker !== 'function') return undefined;
        try {
            return await window.showSaveFilePicker({
                suggestedName: downloadName(metadataText(projectName), format),
                types: [{ description: type.description, accept: { [type.mime]: ['.' + format] } }],
                excludeAcceptAllOption: true,
            });
        } catch (error) {
            if (error.name === 'AbortError') return null;
            if (error.name === 'SecurityError' || error.name === 'NotAllowedError'
                || (format === 'scr' && error.name === 'TypeError')) return undefined;
            throw error;
        }
    }

    async function openWritable(destination) {
        if (!destination) return undefined;
        try {
            return await destination.createWritable();
        } catch (error) {
            if (error.name !== 'SecurityError' && error.name !== 'NotAllowedError') throw error;
        }
    }

    function download(format, projectName, blob) {
        const link = document.createElement('a');
        const url = URL.createObjectURL(blob);
        link.href = url;
        link.download = downloadName(metadataText(projectName), format);
        document.body.append(link);
        link.click();
        link.remove();
        setTimeout(() => URL.revokeObjectURL(url), 60_000);
    }

    async function saveScreenSaver(projectName, response, destination) {
        const file = await openWritable(destination);
        if (file) {
            if (response.body) await response.body.pipeTo(file);
            else await file.close();
            return true;
        }
        download('scr', projectName, await response.blob());
        return false;
    }

    async function writeFile(destination, blob) {
        const file = await destination.createWritable();
        try {
            await file.write(blob);
            await file.close();
        } catch (error) {
            await file.abort().catch(() => {});
            throw error;
        }
    }

    async function save(format, projectName, slides, destination) {
        if (format !== 'pdf' && format !== 'pptx') throw new Error('Choose PDF or PowerPoint for the project export.');
        if (!Array.isArray(slides) || slides.length === 0) throw new Error('Add a slide before exporting this project.');
        slides.forEach((slide, index) => {
            const image = slide?.image;
            if (typeof image !== 'string' || !image.startsWith(jpegPrefix) || image.length === jpegPrefix.length) {
                throw new Error('Could not export slide ' + (index + 1) + '.');
            }
        });

        const title = metadataText(projectName) || 'Cast Me Now project';
        const fileName = downloadName(title, format);
        if (format === 'pdf') {
            const Pdf = window.jspdf?.jsPDF;
            if (!Pdf) throw new Error('The PDF exporter could not be loaded.');
            const pdf = new Pdf({ orientation: 'landscape', unit: 'pt', format: [width, height], compress: true });
            pdf.setProperties({ title });
            slides.forEach(({ image }, index) => {
                if (index > 0) pdf.addPage([width, height], 'landscape');
                pdf.addImage(image, 'JPEG', 0, 0, width, height);
            });
            if (destination) await writeFile(destination, pdf.output('blob'));
            else pdf.save(fileName);
            return;
        }

        if (!window.PptxGenJS) throw new Error('The PowerPoint exporter could not be loaded.');
        const pptx = new window.PptxGenJS();
        const w = width / pointsPerInch;
        const h = height / pointsPerInch;
        pptx.defineLayout({ name: 'CAST_ME_NOW', width: w, height: h });
        pptx.layout = 'CAST_ME_NOW';
        pptx.title = title;
        slides.forEach(({ image, title: slideTitle }, index) => {
            const altText = metadataText(slideTitle) || 'Slide ' + (index + 1);
            pptx.addSlide().addImage({ data: image, x: 0, y: 0, w, h, altText });
        });
        if (destination) await writeFile(destination, await pptx.write({ outputType: 'blob' }));
        else await pptx.writeFile({ fileName });
    }

    window.projectExportFiles = { pick, save, saveScreenSaver, openWritable, download };
})();
