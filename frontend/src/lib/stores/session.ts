import { hashKey, type QueryClient, useQueryClient } from '@tanstack/vue-query';
import { defineStore } from 'pinia';
import { onScopeDispose, shallowRef } from 'vue';
import { useRouter } from 'vue-router';
import { toast } from 'vue-sonner';

import { gotNoApiAnswer } from '#lib/api/errors.js';
import { client } from '#lib/api/generated/client.gen.js';
import { isPublicQuery } from '#lib/api/offlineQueries.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
import { createConnection } from '#lib/services/connection.js';
import { createLogout, currentUserOptions } from '#lib/services/identity.js';
import { unsubscribeDevicePush } from '#lib/services/pushDevice.js';
import { sanitizeNextPath } from '#lib/utils/auth.js';

const identityHash = hashKey(currentUserOptions().queryKey);
function clearPrivateData(queries: QueryClient) {
	queries.getMutationCache().clear();
	queries.removeQueries({
		predicate: (q) => q.queryHash !== identityHash && !isPublicQuery(q.queryHash)
	});
	toast.dismiss();
}
export function loginTarget(raw: unknown) {
	const path = sanitizeNextPath(typeof raw === 'string' ? raw : null);
	if (!path) return '/';
	const url = new URL(path, location.origin);
	if (url.pathname.startsWith('//') || /^\/login\/?$/i.test(url.pathname)) return '/';
	return url.pathname + url.search + url.hash;
}
async function forgetDevice() {
	if ('clearAppBadge' in navigator) await navigator.clearAppBadge().catch(() => {});
	await unsubscribeDevicePush();
}
function watchResponses(refresh: () => Promise<unknown>, probe: () => Promise<void>) {
	const errors = client.interceptors.error.use((error) => {
		if (gotNoApiAnswer(error)) void probe();
		return error;
	});
	const responses = client.interceptors.response.use((response, request, opts) => {
		if (
			response.status === 401 &&
			!opts.url.startsWith('/auth/') &&
			!(opts.url === '/me' && request.method === 'GET')
		)
			void refresh().catch(() => {});
		return response;
	});
	return () => {
		client.interceptors.response.eject(responses);
		client.interceptors.error.eject(errors);
	};
}
export const useSessionStore = defineStore('session', () => {
	const queries = useQueryClient();
	const router = useRouter();
	const options = currentUserOptions();
	const user = shallowRef(queries.getQueryData(options.queryKey));

	const refresh = () => queries.query(options);
	const { beginLogout, settleLogout } = createLogout();
	const connection = createConnection(queries, refresh, settleLogout);
	const clear = () => {
		void queries.cancelQueries({ queryKey: options.queryKey });
		queries.setQueryData(options.queryKey, null);
	};
	const unsubscribe = queries.getQueryCache().subscribe(({ query, type }) => {
		if (type !== 'updated' || query.queryHash !== identityHash) return;
		const next = queries.getQueryData(options.queryKey);
		if (user.value?.id !== next?.id) {
			clearPrivateData(queries);
			if (user.value) void forgetDevice();
		}
		if (next === null && router.currentRoute.value.meta.protected)
			void router.replace({ name: 'login', query: { next: router.currentRoute.value.fullPath } });
		user.value = next;
	});
	onScopeDispose(unsubscribe);
	onScopeDispose(watchResponses(refresh, connection.probe));
	async function signOut(again = false) {
		if (!(await beginLogout(connection.reachable.value))) {
			toast.error(m.login_previous_logout_failed());
			return;
		}
		trackEvent('logout');
		clear();
		if (!again) await router.replace('/');
		if (connection.reachable.value && !(await settleLogout())) connection.offline();
	}
	async function loggedIn() {
		await queries.cancelQueries({ queryKey: options.queryKey });
		if (!(await refresh())) throw new Error('Could not confirm identity');
		await router.replace(loginTarget(router.currentRoute.value.query.next));
	}
	return {
		user,
		...connection,
		refresh,
		clear,
		signOut,
		loggedIn,
		settleLogout
	};
});
