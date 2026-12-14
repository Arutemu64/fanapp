import type { PublicConfigDto } from './generated/types.gen.js';

// Older IndexedDB entries and APIs during a rolling update lack this field.
export function getDeployment(config: Partial<PublicConfigDto> | undefined) {
	return config?.deployment;
}
