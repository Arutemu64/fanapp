import { afterEach, expect, it, vi } from 'vitest';

import { scanFromCamera } from './barcodeCamera.js';

afterEach(() => {
	vi.unstubAllGlobals();
});

it('stops a late camera stream when the scanner closed during the permission prompt', async () => {
	const stop = vi.fn();
	const getUserMedia = vi.fn().mockResolvedValue({ getTracks: () => [{ stop }] });
	vi.stubGlobal('navigator', { mediaDevices: { getUserMedia } });
	vi.stubGlobal('document', { createElement: () => ({ getContext: () => ({}) }) });
	const video = { srcObject: null, play: vi.fn() };
	const status = vi.fn();
	const detach = scanFromCamera(video as unknown as HTMLVideoElement, () => [], vi.fn(), status);
	expect(getUserMedia).toHaveBeenCalledOnce();
	detach();
	await Promise.resolve();
	expect(stop).toHaveBeenCalledOnce();
	expect(video.play).not.toHaveBeenCalled();
	expect(status).not.toHaveBeenCalled();
});
