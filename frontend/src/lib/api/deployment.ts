import type { PublicConfigResponse } from './generated/types.gen.js';

// Older IndexedDB entries and APIs during a rolling update lack this field.
export function getDeployment(config: Partial<PublicConfigResponse> | undefined) {
	return config?.deployment;
}
