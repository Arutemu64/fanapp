/// <reference types="unplugin-icons/types/svelte" />

import type { NavbarAction } from '#lib/types/navigation.js';

declare global {
	namespace App {
		interface Error {
			message: string;
			code?: string;
			errorId?: string;
		}
		interface PageData {
			title?: string;
			actions?: NavbarAction[];
		}
		interface PageState {
			notificationOrigin?: { href: string; userId: string };
			loginStep?: 'email' | 'password' | 'code';
			loginCodeEmail?: string;
		}
	}

	const __APP_VERSION__: string;
	const __APP_BUILD__: string;
}

export {};
