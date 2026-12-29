import { useInterval, watch } from 'runed';

export function useSecondClock(active: () => boolean) {
	let now = $state(Date.now());
	const clock = useInterval(1000, {
		immediate: false,
		immediateCallback: true,
		callback: () => {
			now = Date.now();
		}
	});

	watch(active, (running) => {
		if (running) clock.resume();
		else clock.pause();
	});

	return {
		get now() {
			return now;
		}
	};
}
