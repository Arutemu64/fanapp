import { API_BASE_URL } from '#lib/constants/api.js';

import type { CreateClientConfig } from './generated/client.gen';

import { fetchRecordingConnectionFailures } from './transport';

export const createClientConfig: CreateClientConfig = (config) => ({
	...config,
	baseUrl: API_BASE_URL,
	credentials: 'include',
	fetch: fetchRecordingConnectionFailures
});
