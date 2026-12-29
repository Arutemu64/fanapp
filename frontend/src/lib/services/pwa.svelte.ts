import type { PWAInstallElement } from '@khmyznikov/pwa-install';

import { createContext, getAbortSignal } from 'svelte';

import { trackEvent } from './analytics';

class PwaService {
	readonly #installer = import('@khmyznikov/pwa-install').catch(() => undefined);
	#element: PWAInstallElement | null = null;
	#canInstall = $state(false);
	#isInstalled = $state(false);
	#isApplePlatform = $state(false);
	#isAppleMobilePlatform = $state(false);

	constructor() {
		this.#isInstalled = this.#detectStandalone();
	}

	attach(element: Element) {
		const signal = getAbortSignal();
		element.addEventListener('pwa-install-available-event', this.#syncState, { signal });
		element.addEventListener('pwa-install-success-event', this.#syncState, { signal });
		element.addEventListener('pwa-install-success-event', this.#trackInstalled, { signal });
		element.addEventListener('pwa-user-choice-result-event', this.#syncState, { signal });

		// The attachment can run before the lazy import upgrades the element.
		void this.#installer.then((installer) => {
			if (!signal.aborted && installer && element instanceof installer.PWAInstallElement) {
				this.#element = element;
				this.#syncState();
			}
		});

		return () => {
			if (this.#element === element) this.#element = null;
		};
	}

	#detectStandalone() {
		return (
			window.matchMedia('(display-mode: standalone)').matches ||
			(navigator as { standalone?: boolean }).standalone === true
		);
	}

	readonly #trackInstalled = () => trackEvent('pwa-install');

	readonly #syncState = () => {
		const el = this.#element;
		if (!el) return;

		this.#isInstalled = this.#detectStandalone() || el.isUnderStandaloneMode;
		this.#isApplePlatform = el.isAppleMobilePlatform || el.isAppleDesktopPlatform;
		this.#isAppleMobilePlatform = el.isAppleMobilePlatform;
		this.#canInstall = !this.#isInstalled && (el.isInstallAvailable || this.#isApplePlatform);
	};

	get canInstall() {
		return this.#canInstall;
	}

	get isInstalled() {
		return this.#isInstalled;
	}

	get isApplePlatform() {
		return this.#isApplePlatform;
	}

	get pushRequiresInstall() {
		return this.#isAppleMobilePlatform;
	}

	showInstallDialog() {
		trackEvent('pwa-install-open');
		this.#element?.showDialog(true);
	}
}

const [getPwa, setPwa] = createContext<PwaService>();

export function setPwaService() {
	const service = new PwaService();
	setPwa(service);
	return service;
}

export function getPwaService() {
	return getPwa();
}
