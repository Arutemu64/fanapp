import { tryOnScopeDispose } from '@vueuse/core';
import { type Challenge, solveChallengeWorkers } from 'altcha/lib';
import Pbkdf2Worker from 'altcha/workers/pbkdf2?worker';

import { getCaptchaChallenge } from '#lib/api/generated/sdk.gen.js';

const CAPTCHA_TIMEOUT_MS = 20_000;
const EXPIRY_MARGIN_MS = 30_000;

class CaptchaFailedError extends Error {}

interface Solved {
	token: string | null;
	expiresAt: number | null;
}

async function requestAndSolve(controller: AbortController): Promise<Solved> {
	const timer = setTimeout(() => controller.abort(), CAPTCHA_TIMEOUT_MS);
	try {
		const { data, error } = await getCaptchaChallenge({ signal: controller.signal });
		if (data === undefined) {
			// eslint-disable-next-line @typescript-eslint/only-throw-error -- SDK problem-details body is read by getApiErrorDetail
			throw error;
		}
		if (data.challenge === null) {
			return { token: null, expiresAt: null };
		}

		const challenge = data.challenge as unknown as Challenge;
		const solution = await solveChallengeWorkers({
			challenge,
			concurrency: navigator.hardwareConcurrency || 2,
			createWorker: () => new Pbkdf2Worker(),
			controller
		});
		if (solution === null) {
			throw new CaptchaFailedError('Captcha solve timed out or was aborted');
		}

		const token = btoa(
			JSON.stringify({
				challenge: { parameters: challenge.parameters, signature: challenge.signature },
				solution
			})
		);
		const expiresAtSeconds = challenge.parameters.expiresAt;
		const expiresAt = expiresAtSeconds === undefined ? null : expiresAtSeconds * 1000;
		return { token, expiresAt };
	} finally {
		clearTimeout(timer);
	}
}

export function useCaptcha() {
	let pending: Promise<Solved> | undefined;
	let controller: AbortController | undefined;
	let disposed = false;

	function solve(): Promise<Solved> {
		controller = new AbortController();
		return requestAndSolve(controller);
	}

	function prefetch(): void {
		if (disposed || pending) return;
		const current = solve();
		current.catch(() => {});
		pending = current;
	}

	async function take(): Promise<string | null> {
		const current = pending ?? solve();
		pending = undefined;

		let solved = await current;
		if (solved.expiresAt !== null && Date.now() > solved.expiresAt - EXPIRY_MARGIN_MS) {
			solved = await solve();
		}
		return solved.token;
	}

	function dispose(): void {
		disposed = true;
		controller?.abort();
		pending = undefined;
	}

	tryOnScopeDispose(dispose);

	return { prefetch, take, dispose };
}
