import type AxeBuilder from '@axe-core/playwright';

import type { AccessibleOptions } from './support/axe';

import { test as base, expect } from './browser';
import { ApiMock } from './mocks/api';
import { baselineHandlers } from './mocks/defaults';
import { installSseDouble } from './mocks/sse';
import { axeBuilder, expectAccessible } from './support/axe';

export interface Fixtures {
	api: ApiMock;

	makeAxeBuilder: () => AxeBuilder;
	expectAccessible: (options?: AccessibleOptions) => Promise<void>;
}

export const test = base.extend<Fixtures>({
	api: [
		async ({ context }, use) => {
			await installSseDouble(context);
			const api = new ApiMock(context, baselineHandlers);
			await api.install();
			await use(api);
			expect(api.unmatched, `Unmocked API routes:\n${api.unmatched.join('\n')}`).toEqual([]);
		},
		{ auto: true }
	],

	makeAxeBuilder: async ({ page }, use) => {
		await use(() => axeBuilder(page));
	},

	expectAccessible: async ({ page }, use, testInfo) => {
		await use((options) => expectAccessible(page, testInfo, options));
	}
});

export { expect } from './browser';
export { json } from './mocks/api';
export { loggedInAs, organizer } from './mocks/personas';
