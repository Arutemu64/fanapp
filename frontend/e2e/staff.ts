import type { Page } from '@playwright/test';

import type { Permission } from '../src/lib/api/generated/index.js';

import { guestApi } from './api';
import { config, visitor } from './data';
export async function staffApi(page: Page, permissions: Permission[] = ['*']) {
	await guestApi(page);
	await page.route('**/api/me', (r) =>
		r.fulfill({
			json: { ...visitor, role: permissions.includes('*') ? 'organizer' : 'volunteer', permissions }
		})
	);
	await page.route('**/api/config', (r) => r.fulfill({ json: { ...config, questEnabled: true } }));
}
