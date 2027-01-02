import { onlineManager, type QueryClient } from '@tanstack/vue-query';
import { promiseTimeout } from '@vueuse/core';
import { shallowRef } from 'vue';

import { warmOfflineCache } from '#lib/api/offlineQueries.js';
import { timeoutSignal } from '#lib/utils/fetchTimeout.js';

import { isLogoutPending } from './identity';

const PROBE_TIMEOUT = 3000;
const CONFIRM_OFFLINE_MS = 5000;
const CONFIRM_INTERVAL = 500;

async function ping() {
	try {
		const response = await fetch('/api/debug/health', {
			cache: 'no-store',
			signal: timeoutSignal(PROBE_TIMEOUT)
		});
		if (!response.ok) return false;
		const body: unknown = await response.json();
		if (typeof body !== 'object' || body === null || !('status' in body)) return false;
		return body.status === 'healthy';
	} catch {
		return false;
	}
}

// A radio can take a few seconds to wake after the screen unlocks.
async function confirmLoss(isCurrent: () => boolean) {
	const until = Date.now() + CONFIRM_OFFLINE_MS;
	while (isCurrent() && navigator.onLine) {
		if (await ping()) return false;
		if (Date.now() >= until) break;
		await promiseTimeout(CONFIRM_INTERVAL);
	}
	return isCurrent();
}

export function createConnection(
	queries: QueryClient,
	refresh: () => Promise<unknown>,
	settleLogout: () => Promise<boolean>
) {
	const reachable = shallowRef(navigator.onLine);
	let inflight: Promise<void> | undefined;
	let revision = 0;
	function offline() {
		revision++;
		inflight = undefined;
		reachable.value = false;
		onlineManager.setOnline(false);
	}
	async function recover(version: number, initial: boolean) {
		if (!(await ping()) || version !== revision) return false;
		if (!(await settleLogout()) || version !== revision) return false;
		await refresh();
		if (version !== revision || isLogoutPending()) return false;
		reachable.value = true;
		onlineManager.setOnline(true);
		if (!initial) void queries.invalidateQueries();
		void warmOfflineCache(queries);
		return true;
	}
	function reconnect(initial = false) {
		if (!navigator.onLine) {
			offline();
			return Promise.resolve();
		}
		if (inflight) return inflight;
		const version = revision;
		inflight = recover(version, initial)
			.catch(() => false)
			.then((ok) => {
				if (!ok && version === revision) offline();
			})
			.finally(() => {
				if (version === revision) inflight = undefined;
			});
		return inflight;
	}
	let checking = false;
	async function probe() {
		if (checking || inflight || !reachable.value) return;
		checking = true;
		const version = revision;
		try {
			if (await confirmLoss(() => version === revision)) offline();
		} finally {
			checking = false;
		}
	}
	return { reachable, reconnect, offline, probe };
}
