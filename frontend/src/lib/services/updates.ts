import {
	createInjectionState,
	useDocumentVisibility,
	useEventListener,
	useIntervalFn,
	useTimeoutFn
} from '@vueuse/core';
import { computed, shallowRef, watch } from 'vue';

import { trackEvent } from './analytics';

const CHECK_INTERVAL = 15 * 60 * 1000;
const [provideUpdates, injectUpdates] = createInjectionState(() => {
	const hasSw = 'serviceWorker' in navigator;
	const registration = shallowRef<ServiceWorkerRegistration>();
	const installing = shallowRef<ServiceWorker | null>(null);
	const waiting = shallowRef<ServiceWorker | null>(null);
	const visible = useDocumentVisibility();
	let controlled = hasSw && !!navigator.serviceWorker.controller;
	let destination: string | undefined;
	let applying = false;
	let loading = false;
	function load() {
		if (loading) return;
		loading = true;
		if (destination) location.assign(destination);
		else location.reload();
	}
	const fallback = useTimeoutFn(load, 3000, { immediate: false });
	function apply(target?: string) {
		if (!waiting.value || applying) return;
		applying = true;
		destination = target;
		trackEvent('app-update');
		fallback.start();
		waiting.value.postMessage('skipWaiting');
	}
	function check() {
		if (visible.value === 'visible' && navigator.onLine && !registration.value?.installing)
			void registration.value?.update().catch(() => {});
	}
	if (import.meta.env.PROD && hasSw) {
		const container = navigator.serviceWorker;
		useEventListener(container, 'controllerchange', () => {
			if (controlled) load();
			controlled = true;
		});
		useEventListener(registration, 'updatefound', () => {
			installing.value = registration.value?.installing ?? null;
		});
		useEventListener(installing, 'statechange', () => {
			if (installing.value?.state === 'installed' && controlled)
				waiting.value = registration.value?.waiting ?? null;
		});
		watch(visible, check);
		useIntervalFn(check, CHECK_INTERVAL);
		void register();
	}
	async function register() {
		try {
			const reg = await navigator.serviceWorker.register('/service-worker.js', { type: 'module' });
			registration.value = reg;
			installing.value = reg.installing;
			if (controlled) waiting.value = reg.waiting;
		} catch {
			// Storage-restricted browsers can still run online.
		}
	}
	return { available: computed(() => !!waiting.value), apply };
});

export { provideUpdates };

export function useUpdates() {
	const context = injectUpdates();
	if (!context) throw new Error('useUpdates requires provideUpdates');
	return context;
}
