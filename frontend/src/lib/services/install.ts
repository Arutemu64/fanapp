import type { PWAInstallElement } from '@khmyznikov/pwa-install';

import { createInjectionState, useEventListener, useMediaQuery } from '@vueuse/core';
import { onMounted, onScopeDispose, readonly, shallowRef } from 'vue';

import { m } from '#lib/paraglide/messages.js';

import { trackEvent } from './analytics';

const [provideInstall, injectInstall] = createInjectionState(() => {
	const installed = useMediaQuery('(display-mode: standalone)');
	const element = shallowRef<PWAInstallElement>();
	const pushRequiresInstall = shallowRef(false);
	const available = shallowRef(false);
	function sync() {
		const el = element.value;
		pushRequiresInstall.value = !!el?.isAppleMobilePlatform;
		available.value =
			!!el &&
			!installed.value &&
			!el.isUnderStandaloneMode &&
			(el.isInstallAvailable || el.isAppleMobilePlatform || el.isAppleDesktopPlatform);
	}
	useEventListener(element, ['pwa-install-available-event', 'pwa-user-choice-result-event'], sync);
	useEventListener(element, 'pwa-install-success-event', () => {
		trackEvent('pwa-install');
		sync();
	});
	onMounted(() => {
		if (installed.value && 'storage' in navigator && 'persist' in navigator.storage)
			void navigator.storage.persist().catch(() => {});
	});
	let disposed = false;
	onMounted(async () => {
		const installer = await import('@khmyznikov/pwa-install').catch(() => undefined);
		if (disposed || !installer) return;
		const el = new installer.PWAInstallElement();
		el.setAttribute('manual-chrome', '');
		el.setAttribute('manual-apple', '');
		el.setAttribute('manifest-url', '/manifest.json');
		el.setAttribute('icon', '/icons/icon-512.png');
		el.setAttribute('name', m.app_name());
		element.value = el;
		document.body.append(el);
		sync();
	});
	onScopeDispose(() => {
		disposed = true;
		element.value?.remove();
	});
	function install() {
		trackEvent('pwa-install-open');
		element.value?.showDialog(true);
	}
	return {
		pushRequiresInstall: readonly(pushRequiresInstall),
		installed: readonly(installed),
		available: readonly(available),
		install
	};
});

export { provideInstall };

export function useInstall() {
	const context = injectInstall();
	if (!context) throw new Error('useInstall requires provideInstall');
	return context;
}
