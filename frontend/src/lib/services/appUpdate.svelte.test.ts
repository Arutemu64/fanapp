import { describe, expect, it, vi } from 'vitest';

import { AppUpdateService } from './appUpdate.svelte';

function startUpdates() {
	const worker = Object.assign(new EventTarget(), { state: 'installing' });
	const registration = Object.assign(new EventTarget(), {
		installing: null as typeof worker | null,
		waiting: null as typeof worker | null,
		update: vi.fn(async () => {})
	});
	const ready = Promise.withResolvers<typeof registration>();
	const serviceWorker = Object.assign(new EventTarget(), { controller: {}, ready: ready.promise });
	vi.stubGlobal('navigator', { serviceWorker, onLine: true });
	vi.stubGlobal('document', Object.assign(new EventTarget(), { visibilityState: 'visible' }));
	const service = new AppUpdateService();
	const controller = new AbortController();
	service.start(controller.signal);

	return {
		service,
		stop: () => controller.abort(),
		update: registration.update,
		register() {
			ready.resolve(registration);
			return ready.promise;
		},
		startInstall() {
			registration.installing = worker;
			registration.dispatchEvent(new Event('updatefound'));
		},
		finishInstall() {
			registration.installing = null;
			registration.waiting = worker;
			worker.state = 'installed';
			worker.dispatchEvent(new Event('statechange'));
		}
	};
}

describe('app updates', () => {
	it('adopts an update installed while watching', async () => {
		const updates = startUpdates();
		await updates.register();
		updates.startInstall();
		updates.finishInstall();
		updates.stop();
		expect(updates.service.available).toBe(true);
	});

	it('ignores a registration that becomes ready after teardown', async () => {
		const updates = startUpdates();
		updates.stop();
		await updates.register();
		expect(updates.update).not.toHaveBeenCalled();
	});

	it.each(['before', 'during'])('ignores updates stopped %s installation', async (when) => {
		const updates = startUpdates();
		await updates.register();
		if (when === 'before') updates.stop();
		updates.startInstall();
		if (when === 'during') updates.stop();
		updates.finishInstall();
		expect(updates.service.available).toBe(false);
	});
});
