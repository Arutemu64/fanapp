import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

async function loadReachability() {
	vi.resetModules();
	return import('./reachability');
}

function healthResponse(status = 200): Response {
	return Response.json({ status: 'healthy' }, { status });
}

beforeEach(() => {
	vi.useFakeTimers();
	vi.stubGlobal('navigator', { onLine: true });
});

afterEach(() => {
	vi.useRealTimers();
	vi.unstubAllGlobals();
});

describe('probeReachability', () => {
	it('stays online when a retry inside the confirm window succeeds', async () => {
		const fetchMock = vi
			.fn<typeof fetch>()
			.mockRejectedValueOnce(new TypeError('Failed to fetch'))
			.mockResolvedValueOnce(healthResponse());
		vi.stubGlobal('fetch', fetchMock);
		const { isReachable, onReachableChange, probeReachability } = await loadReachability();
		const listener = vi.fn();
		onReachableChange(listener);

		const probe = probeReachability();
		await vi.advanceTimersByTimeAsync(1000);

		await expect(probe).resolves.toBe(true);
		expect(isReachable()).toBe(true);
		expect(listener).not.toHaveBeenCalled();
		expect(fetchMock).toHaveBeenCalledTimes(2);
	});

	it('goes offline once the whole confirm window fails', async () => {
		vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockRejectedValue(new TypeError('Failed')));
		const { isReachable, probeReachability } = await loadReachability();

		const probe = probeReachability();
		await vi.advanceTimersByTimeAsync(6000);

		await expect(probe).resolves.toBe(false);
		expect(isReachable()).toBe(false);
	});

	it('trusts a device that reports no network and skips the window', async () => {
		vi.stubGlobal('navigator', { onLine: false });
		const fetchMock = vi.fn<typeof fetch>().mockRejectedValue(new TypeError('Failed'));
		vi.stubGlobal('fetch', fetchMock);
		const { isReachable, probeReachability } = await loadReachability();

		await expect(probeReachability()).resolves.toBe(false);
		expect(isReachable()).toBe(false);
		expect(fetchMock).toHaveBeenCalledTimes(1);
	});

	it('treats a gateway status as the backend being unreachable', async () => {
		vi.stubGlobal('navigator', { onLine: false });
		vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockResolvedValue(healthResponse(502)));
		const { isReachable, probeReachability } = await loadReachability();

		await expect(probeReachability()).resolves.toBe(false);
		expect(isReachable()).toBe(false);
	});

	it.each([
		new Response('<html>Wi-Fi</html>'),
		Response.json({ status: 'unhealthy' }),
		healthResponse(500)
	])('rejects an invalid health response %#', async (response) => {
		vi.stubGlobal('navigator', { onLine: false });
		vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockResolvedValue(response));
		const { probeReachability } = await loadReachability();
		await expect(probeReachability()).resolves.toBe(false);
	});

	it('lets a response that repeats "reachable" cancel a pending offline verdict', async () => {
		vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockRejectedValue(new TypeError('Failed')));
		const { isReachable, markReachable, probeReachability } = await loadReachability();

		const probe = probeReachability();
		await vi.advanceTimersByTimeAsync(600);
		markReachable(true);
		await vi.advanceTimersByTimeAsync(6000);

		await probe;
		expect(isReachable()).toBe(true);
	});

	it('drops its verdict when fresher evidence landed while it was in flight', async () => {
		let failPing!: (error: Error) => void;
		const pending = new Promise<Response>((_, reject) => {
			failPing = reject;
		});
		vi.stubGlobal('fetch', vi.fn<typeof fetch>().mockReturnValue(pending));
		const { isReachable, markReachable, probeReachability } = await loadReachability();
		markReachable(false);

		const probe = probeReachability();
		markReachable(true);
		failPing(new TypeError('Failed'));

		await expect(probe).resolves.toBe(false);
		expect(isReachable()).toBe(true);
	});
});
