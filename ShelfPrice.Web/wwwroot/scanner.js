// Sends greyscale pictures from the camera or a photo to the server, which reads the barcode.
const MAX_SIDE = 1000;
let stream = null;
let session = 0;

async function decode(source, width, height) {
    const scale = Math.min(1, MAX_SIDE / Math.max(width, height));
    const w = Math.round(width * scale), h = Math.round(height * scale);
    const canvas = document.createElement('canvas');
    canvas.width = w;
    canvas.height = h;
    const context = canvas.getContext('2d', { willReadFrequently: true });
    context.drawImage(source, 0, 0, w, h);
    const rgba = context.getImageData(0, 0, w, h).data;
    const grey = new Uint8Array(w * h);
    for (let i = 0; i < grey.length; i++) {
        grey[i] = (rgba[i * 4] * 77 + rgba[i * 4 + 1] * 150 + rgba[i * 4 + 2] * 29) >> 8;
    }
    const response = await fetch(`scan/decode?width=${w}&height=${h}`, {
        method: 'POST', body: grey, headers: { 'Content-Type': 'application/octet-stream' },
    });
    if (!response.ok) throw new Error(`Barcode reading failed (${response.status})`);
    return (await response.text()) || null;
}

// Returns null when the camera started, or the reason it didn't.
export async function start(video, page) {
    stop();
    if (!navigator.mediaDevices?.getUserMedia) return 'insecure';
    const mine = ++session;
    let opened;
    try {
        opened = await navigator.mediaDevices.getUserMedia({
            audio: false,
            video: { facingMode: { ideal: 'environment' }, width: { ideal: 1280 }, height: { ideal: 720 } },
        });
    } catch (error) {
        return error.name === 'NotAllowedError' ? 'denied' : error.name === 'NotFoundError' ? 'missing' : 'failed';
    }
    if (mine !== session) { // stopped or left the page while the permission prompt was open
        opened.getTracks().forEach(t => t.stop());
        return null;
    }
    stream = opened;
    video.srcObject = stream;
    await video.play().catch(() => { });
    watch(video, page, mine);
    return null;
}

async function watch(video, page, mine) {
    let last = null, failures = 0;
    while (mine === session) {
        await new Promise(resolve => setTimeout(resolve, 150));
        if (mine !== session || !video.videoWidth) continue;
        let code = null;
        try {
            code = await decode(video, video.videoWidth, video.videoHeight);
            failures = 0;
        } catch {
            if (++failures < 5) continue;
            if (mine === session) { stop(); await page.invokeMethodAsync('CameraFailed'); }
            return;
        }
        if (mine !== session || !code) continue;
        // The same code must be read twice, which rules out one-off misreads.
        if (code === last) {
            stop();
            await page.invokeMethodAsync('Scanned', code);
            return;
        }
        last = code;
    }
}

export function stop() {
    session++;
    stream?.getTracks().forEach(t => t.stop());
    stream = null;
}

// Lets the page read barcodes from a chosen or newly taken photo.
export function watchPhotos(input, page) {
    input.addEventListener('change', async () => {
        const file = input.files[0];
        input.value = '';
        if (!file) return;
        let code = null;
        try {
            const picture = await createImageBitmap(file);
            code = await decode(picture, picture.width, picture.height);
            picture.close();
        } catch { /* reported as "no barcode found" */ }
        await page.invokeMethodAsync('PhotoRead', code);
    });
}
