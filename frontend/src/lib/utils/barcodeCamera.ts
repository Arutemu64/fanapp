import { type BarcodeFormat, readBarcode } from './barcodeReader.js';

export type CameraStatus = 'starting' | 'scanning' | 'denied' | 'unavailable' | 'failed';

const CAMERA_CONSTRAINTS: MediaStreamConstraints = {
	audio: false,
	video: {
		facingMode: { ideal: 'environment' },
		width: { ideal: 1280 },
		height: { ideal: 720 }
	}
};

const SCAN_INTERVAL_MS = 150;

function statusForCameraError(error: unknown): CameraStatus {
	if (!(error instanceof DOMException)) {
		return 'failed';
	}
	switch (error.name) {
		case 'NotAllowedError':
		case 'SecurityError':
			return 'denied';
		case 'NotFoundError':
		case 'OverconstrainedError':
			return 'unavailable';
		default:
			return 'failed';
	}
}

function createFrameReader(video: HTMLVideoElement) {
	const canvas = document.createElement('canvas');
	const context = canvas.getContext('2d', { willReadFrequently: true });
	if (!context) return null;
	return (formats: readonly BarcodeFormat[]) => {
		if (video.readyState < HTMLMediaElement.HAVE_CURRENT_DATA) return null;
		const { videoWidth: width, videoHeight: height } = video;
		canvas.width = width;
		canvas.height = height;
		context.drawImage(video, 0, 0, width, height);
		return readBarcode(context.getImageData(0, 0, width, height), formats);
	};
}

async function startVideo(video: HTMLVideoElement, signal: AbortSignal) {
	const stream = await navigator.mediaDevices.getUserMedia(CAMERA_CONSTRAINTS);
	function stopTracks() {
		for (const track of stream.getTracks()) track.stop();
	}
	if (signal.aborted) {
		stopTracks();
		return;
	}
	signal.addEventListener(
		'abort',
		() => {
			stopTracks();
			video.srcObject = null;
		},
		{ once: true }
	);
	video.srcObject = stream;
	await video.play();
}

export function scanFromCamera(
	video: HTMLVideoElement,
	formats: () => readonly BarcodeFormat[],
	onDetect: (text: string) => void,
	onStatus: (status: CameraStatus) => void
) {
	const teardown = new AbortController();
	const stopped = () => teardown.signal.aborted;
	let timer: ReturnType<typeof setTimeout> | undefined;
	const read = createFrameReader(video);

	async function start() {
		if (!('mediaDevices' in navigator) || read === null) {
			onStatus('unavailable');
			return;
		}
		try {
			await startVideo(video, teardown.signal);
		} catch (error) {
			if (stopped()) return;
			onStatus(statusForCameraError(error));
			teardown.abort();
			return;
		}
		if (stopped()) return;
		onStatus('scanning');
		void readFrame();
	}

	async function readFrame() {
		if (stopped() || read === null) return;
		let text: string | null;
		try {
			text = await read(formats());
		} catch {
			if (stopped()) return;
			onStatus('failed');
			teardown.abort();
			return;
		}
		if (stopped()) return;
		if (text) {
			onDetect(text);
			return;
		}
		timer = setTimeout(() => void readFrame(), SCAN_INTERVAL_MS);
	}

	void start();

	return () => {
		teardown.abort();
		clearTimeout(timer);
	};
}
