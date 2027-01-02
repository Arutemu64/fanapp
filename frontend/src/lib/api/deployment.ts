import type { PublicDeploymentResponse } from './generated/index.js';

// Older saved configurations can lack deployment data even though the current API requires it.
export function getDeployment(config?: { deployment?: PublicDeploymentResponse | null }) {
	return config?.deployment ?? undefined;
}
