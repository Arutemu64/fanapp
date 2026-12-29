import type { QueryClient } from '@tanstack/svelte-query';

import type { CurrentUserResponse } from '#lib/api/generated/index.js';

import { checkPushSubscription } from '#lib/api/generated/index.js';
import { browserPush } from '#lib/services/pushBrowser.js';
import { reachability } from '#lib/services/reachability.js';
import { anySignal, FIRST_PAINT_TIMEOUT_MS, timeoutSignal } from '#lib/utils/fetchTimeout.js';
import { getRoleLabel } from '#lib/utils/users.js';

import {
	CACHE_LABELS,
	type CacheEntry,
	type DiagnosticsSnapshot,
	type PushDiagnostics,
	type ServiceWorkerStatus,
	type StorageDiagnostics
} from './diagnostics.js';

interface DiagnosticsInput {
	user: CurrentUserResponse | null;
	version: string;
	build: string;
	installed: boolean;
	queryClient: QueryClient;
	signal: AbortSignal;
}

export async function collectDiagnostics({
	user,
	version,
	build,
	installed,
	queryClient,
	signal
}: DiagnosticsInput): Promise<DiagnosticsSnapshot> {
	const [serviceWorker, push, storage] = await Promise.all([
		readServiceWorker(),
		readPush(user !== null, signal),
		readStorage()
	]);
	return {
		version,
		build,
		account: user ? `@${user.username} · ${getRoleLabel(user.role)}` : null,
		installed,
		userAgent: navigator.userAgent,
		serverReachable: reachability.current,
		deviceOnline: reachability.deviceOnline,
		serviceWorker,
		push,
		storage,
		cache: readCache(queryClient)
	};
}

async function readServiceWorker(): Promise<ServiceWorkerStatus> {
	if (!('serviceWorker' in navigator)) return 'unsupported';
	const registration = await navigator.serviceWorker.getRegistration().catch(() => undefined);
	if (!registration) return 'none';
	if (registration.waiting) return 'update-waiting';
	if (registration.active) return 'active';
	return 'installing';
}

async function readPush(signedIn: boolean, signal: AbortSignal): Promise<PushDiagnostics> {
	if (!browserPush.isSupported()) {
		return {
			permission: 'unsupported',
			subscribed: false,
			pushService: null,
			serverRegistered: null
		};
	}
	const subscription = await browserPush.getSubscription().catch(() => null);
	let serverRegistered: boolean | null = null;
	if (subscription && signedIn && !signal.aborted && reachability.current) {
		const { data } = await checkPushSubscription({
			body: { endpoint: subscription.endpoint },
			signal: anySignal([signal, timeoutSignal(FIRST_PAINT_TIMEOUT_MS)])
		});
		serverRegistered = data?.subscribed ?? null;
	}
	return {
		permission: browserPush.permission(),
		subscribed: subscription !== null,
		pushService: subscription ? new URL(subscription.endpoint).host : null,
		serverRegistered
	};
}

async function readStorage(): Promise<StorageDiagnostics> {
	const storage = navigator.storage as Partial<StorageManager> | undefined;
	const [estimate, persisted] = await Promise.all([
		storage?.estimate?.().catch(() => undefined),
		storage?.persisted?.().catch(() => undefined)
	]);
	return {
		usageBytes: estimate?.usage ?? null,
		quotaBytes: estimate?.quota ?? null,
		persisted: persisted ?? null
	};
}

function readCache(client: QueryClient): CacheEntry[] {
	const newestById: Record<string, number> = {};
	for (const query of client.getQueryCache().getAll()) {
		const [{ _id }] = query.queryKey as [{ _id: string }];
		if (!(_id in CACHE_LABELS) || query.state.data === undefined) continue;
		const updatedAt = query.state.dataUpdatedAt;
		newestById[_id] = Math.max(newestById[_id] ?? 0, updatedAt);
	}
	const entries: CacheEntry[] = [];
	for (const [id, label] of Object.entries(CACHE_LABELS)) {
		const updatedAt = newestById[id];
		if (updatedAt !== undefined) entries.push({ label: label(), updatedAt });
	}
	return entries;
}
