export function createDebounce(delayMs: number) {
	let timer: ReturnType<typeof setTimeout> | undefined;

	function cancel() {
		clearTimeout(timer);
		timer = undefined;
	}

	function schedule(callback: () => void) {
		cancel();
		timer = setTimeout(() => {
			timer = undefined;
			callback();
		}, delayMs);
	}

	return {
		cancel,
		schedule,
		get pending() {
			return timer !== undefined;
		}
	};
}
