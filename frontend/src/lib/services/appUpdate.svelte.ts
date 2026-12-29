import { useInterval } from 'runed';
import { createContext, getAbortSignal } from 'svelte';
import { on } from 'svelte/events';

const UPDATE_POLL_MS = 15 * 60 * 1000;

const ACTIVATION_TIMEOUT_MS = 3000;

export class AppUpdateService {
	#waitingWorker = $state<ServiceWorker | null>(null);
	#registration: ServiceWorkerRegistration | null = null;
	#targetUrl: string | null = null;
	#applying = false;
	#loading = false;

	get available() {
		return this.#waitingWorker !== null;
	}

	start(signal: AbortSignal) {
		const container = navigator.serviceWorker;
		const hadController = !!container.controller;

		void container.ready.then((reg) => {
			if (signal.aborted) return;
			this.#registration = reg;
			this.#adoptWaiting(reg);

			const watchInstalling = () => {
				if (reg.installing) this.#watchInstalling(reg, reg.installing, signal);
			};
			watchInstalling();
			on(reg, 'updatefound', watchInstalling, { signal });
			this.check();
		});

		on(
			container,
			'controllerchange',
			() => {
				if (hadController) this.#load();
			},
			{ signal }
		);
		on(document, 'visibilitychange', this.check, { signal });
	}

	apply(targetUrl?: string) {
		if (!this.#waitingWorker || this.#applying) return;
		this.#applying = true;
		this.#targetUrl = targetUrl ?? null;
		setTimeout(() => this.#load(), ACTIVATION_TIMEOUT_MS);
		this.#waitingWorker.postMessage('skipWaiting');
	}

	#load() {
		if (this.#loading) return;
		this.#loading = true;
		if (this.#targetUrl) {
			window.location.href = this.#targetUrl;
		} else {
			window.location.reload();
		}
	}

	#adoptWaiting(reg: ServiceWorkerRegistration) {
		if (reg.waiting) {
			this.#waitingWorker = reg.waiting;
		}
	}

	#watchInstalling(reg: ServiceWorkerRegistration, worker: ServiceWorker, signal: AbortSignal) {
		on(
			worker,
			'statechange',
			() => {
				if (worker.state === 'installed' && navigator.serviceWorker.controller) {
					this.#adoptWaiting(reg);
				}
			},
			{ signal }
		);
	}

	readonly check = () => {
		if (document.visibilityState !== 'visible') return;
		if (!navigator.onLine) return;
		if (this.#registration?.installing) return;
		this.#registration?.update().catch(() => undefined);
	};
}

const [getAppUpdate, setAppUpdate] = createContext<AppUpdateService>();

export function setAppUpdateService() {
	const service = new AppUpdateService();
	if ('serviceWorker' in navigator) {
		$effect(() => service.start(getAbortSignal()));
		useInterval(UPDATE_POLL_MS, { callback: service.check });
	}
	setAppUpdate(service);
	return service;
}

export function getAppUpdateService() {
	return getAppUpdate();
}
