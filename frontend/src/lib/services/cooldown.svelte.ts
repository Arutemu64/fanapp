import { useInterval } from 'runed';
import { onDestroy } from 'svelte';

const DEFAULT_COOLDOWN_SECONDS = 60;

export class ResendCooldown {
	remaining = $state(0);

	readonly #seconds: number;
	#destroyed = false;
	readonly #ticker = useInterval(1000, {
		immediate: false,
		callback: () => {
			this.remaining = Math.max(0, this.remaining - 1);
			if (!this.remaining) this.stop();
		}
	});

	constructor(seconds = DEFAULT_COOLDOWN_SECONDS) {
		this.#seconds = seconds;
		onDestroy(() => {
			this.#destroyed = true;
			this.stop();
		});
	}

	start(): void {
		if (this.#destroyed) return;
		this.stop();
		this.remaining = this.#seconds;
		this.#ticker.resume();
	}

	stop(): void {
		this.#ticker.pause();
	}

	reset(): void {
		this.stop();
		this.remaining = 0;
	}
}
