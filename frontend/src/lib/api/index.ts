import { getApiErrorCode } from './errors';
import { client } from './generated/client.gen';
import { HttpFailure, isConnectionFailure } from './transport';

// Keep HTTP status even when a proxy returns HTML or the error body was interrupted.
const errorId = client.interceptors.error.use((error: unknown, response?: Response) => {
	if (!response || response.ok) return error;
	if (error instanceof Error && !isConnectionFailure(error)) return error;
	return getApiErrorCode(error) ? error : new HttpFailure(response.status);
});
if (import.meta.hot) import.meta.hot.dispose(() => client.interceptors.error.eject(errorId));
