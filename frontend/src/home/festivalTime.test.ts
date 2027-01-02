import { expect, test } from 'vitest';

import { countdown, festivalTime } from './festivalTime';

test('the venue zone can change the date independently of the phone', () => {
	expect(festivalTime('2027-03-31T21:00:00Z', 'Asia/Yekaterinburg')).toEqual({
		date: '1 апреля 2027, четверг',
		time: '02:00'
	});
});
test.each([undefined, '', 'Invalid/Zone'])(
	'missing or unknown timezone %s uses Moscow time',
	(zone) => {
		expect(festivalTime('2027-03-31T21:00:00Z', zone).time).toBe('00:00');
	}
);
test('countdown splits full seconds and stops at zero', () => {
	expect(countdown(90_061_999).map((unit) => unit.value)).toEqual(['01', '01', '01', '01']);
	expect(countdown(-1).map((unit) => unit.value)).toEqual(['00', '00', '00', '00']);
});
