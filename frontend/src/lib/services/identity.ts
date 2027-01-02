import { queryOptions } from '@tanstack/vue-query';

import { getCurrentUserQueryKey } from '#lib/api/generated/@tanstack/vue-query.gen.js';
import { getCurrentUser, logout } from '#lib/api/generated/index.js';
import { anySignal, timeoutSignal } from '#lib/utils/fetchTimeout.js';
import { readStorage, removeStorage, writeStorage } from '#lib/utils/safeStorage.js';

export const pendingKey = 'fanfan-vue:pending-logout';
export function isLogoutPending() {
	return readStorage('local', pendingKey) === '1';
}

// A new login must wait for any in-flight revocation to finish.
export function createLogout() {
	let pending: Promise<boolean> | undefined;
	async function revoke() {
		const { response } = await logout({ signal: timeoutSignal(8000) });
		if (!response?.ok && response?.status !== 401 && response?.status !== 403) return false;
		removeStorage('local', pendingKey);
		return !isLogoutPending();
	}
	function settleLogout() {
		if (pending) return pending;
		if (!isLogoutPending()) return Promise.resolve(true);
		pending = revoke().finally(() => {
			pending = undefined;
		});
		return pending;
	}
	async function beginLogout(online: boolean) {
		if (writeStorage('local', pendingKey, '1')) return true;
		return online && (await revoke());
	}
	return { beginLogout, settleLogout };
}

const IDENTITY_TIMEOUT_MS = 3500;

export function currentUserOptions() {
	return queryOptions({
		queryKey: getCurrentUserQueryKey(),
		gcTime: Infinity,
		networkMode: 'always',
		retry: false,
		staleTime: 0,
		queryFn: async ({ signal }) => {
			if (isLogoutPending()) return null;
			const { data, error, response } = await getCurrentUser({
				signal: anySignal([signal, timeoutSignal(IDENTITY_TIMEOUT_MS)])
			});
			if (response?.status === 401 || response?.status === 403) return null;
			// eslint-disable-next-line @typescript-eslint/only-throw-error -- SDK problem-details body is classified by query error handlers
			if (!data?.id) throw error ?? new Error('Invalid identity response');
			return data;
		}
	});
}
