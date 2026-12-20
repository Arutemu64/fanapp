import { isBackendUnreachableStatus } from '#lib/services/reachability.js';
import { anySignal, timeoutSignal } from '#lib/utils/fetchTimeout.js';

const connectionFailures = new WeakSet<object>();

function recordConnectionFailure(error: unknown): never {
	if (error instanceof TypeError) {
		connectionFailures.add(error);
	}
	throw error;
}

const BODY_READS = ['text', 'json', 'arrayBuffer', 'blob', 'formData'] as const;

function recordBodyReadFailures(response: Response): Response {
	for (const method of BODY_READS) {
		const read = response[method].bind(response);
		response[method] = () => {
			if (response.bodyUsed) return read();
			return read().catch(recordConnectionFailure);
		};
	}
	return response;
}

const REQUEST_TIMEOUT_MS = 15_000;

function writeOptions(
	input: RequestInfo | URL,
	init: RequestInit | undefined,
	signal: AbortSignal
): RequestInit {
	const request = input instanceof Request ? input : undefined;
	const method = (init?.method ?? request?.method ?? 'GET').toUpperCase();
	const options = { ...init, signal };
	if (!['GET', 'HEAD', 'OPTIONS'].includes(method)) {
		const headers = new Headers(init?.headers ?? request?.headers);
		headers.set('X-FanFan-Client', 'web');
		options.headers = headers;
	}
	return options;
}

export function fetchRecordingConnectionFailures(
	input: RequestInfo | URL,
	init?: RequestInit
): Promise<Response> {
	const callerSignal = input instanceof Request ? input.signal : init?.signal;
	const deadline = timeoutSignal(REQUEST_TIMEOUT_MS);
	const signal = callerSignal ? anySignal([callerSignal, deadline]) : deadline;
	return globalThis
		.fetch(input, writeOptions(input, init, signal))
		.then(recordBodyReadFailures, recordConnectionFailure);
}

export function isConnectionFailure(error: unknown): boolean {
	if (error instanceof TypeError) {
		return connectionFailures.has(error);
	}
	return error instanceof DOMException && error.name === 'TimeoutError';
}

// Keep the HTTP status without passing a proxy's HTML to the UI or error reporting.
export class HttpFailure extends Error {
	constructor(readonly status: number) {
		super(`HTTP ${status}`);
	}
}

export function gotNoApiAnswer(error: unknown): boolean {
	return (
		isConnectionFailure(error) ||
		(error instanceof HttpFailure && isBackendUnreachableStatus(error.status))
	);
}
