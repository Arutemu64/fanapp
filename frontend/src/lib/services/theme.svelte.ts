import { useEventListener } from 'runed';
import { createContext } from 'svelte';
import { MediaQuery } from 'svelte/reactivity';

import { readStorage, removeStorage, writeStorage } from '#lib/utils/safeStorage.js';

import { trackEvent } from './analytics';

export type ThemeMode = 'system' | 'light' | 'dark';

const THEME_MODE_KEY = 'theme-mode';
const THEME_COLOR_LIGHT = '#ffffff';
const THEME_COLOR_DARK = '#0a0a0a';

function readThemeMode(): ThemeMode {
	const stored = readStorage('local', THEME_MODE_KEY);
	return stored === 'light' || stored === 'dark' ? stored : 'system';
}

function applyTheme(mode: ThemeMode, isDark: boolean): void {
	document.documentElement.classList.toggle('dark', isDark);

	document
		.querySelector('meta[name="color-scheme"]')
		?.setAttribute('content', mode === 'system' ? 'light dark' : mode);
	document
		.querySelector('meta[name="theme-color"]')
		?.setAttribute('content', isDark ? THEME_COLOR_DARK : THEME_COLOR_LIGHT);
}

class ThemeService {
	#mode = $state(readThemeMode());

	get mode(): ThemeMode {
		return this.#mode;
	}

	constructor() {
		const prefersDark = new MediaQuery('(prefers-color-scheme: dark)');
		$effect(() => {
			const mode = this.#mode;
			applyTheme(mode, mode === 'system' ? prefersDark.current : mode === 'dark');
		});
		useEventListener(window, 'storage', ({ key }) => {
			if (key === THEME_MODE_KEY || key === null) this.#mode = readThemeMode();
		});
	}

	setMode(mode: ThemeMode): void {
		this.#mode = mode;
		if (mode === 'system') {
			removeStorage('local', THEME_MODE_KEY);
		} else {
			writeStorage('local', THEME_MODE_KEY, mode);
		}
		trackEvent('theme-change', { mode });
	}
}

const [getThemeService, setTheme] = createContext<ThemeService>();

export { getThemeService };

export function setThemeService() {
	setTheme(new ThemeService());
}
