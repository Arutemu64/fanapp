import { m } from '#lib/paraglide/messages.js';

interface Rect {
	x: number;
	y: number;
	w: number;
	h: number;
}

export interface Space extends Rect {
	floor?: () => string;
}

export interface VenuePlan {
	id: string;
	label: () => string;
	alt: () => string;
	viewBox: string;
	walls: string;
	pillars: Rect[];
	stairs: Rect[];
	wells: Rect[];
	columns: [number, number, number][];
	captions: { x: number; y: number; text: () => string }[];
	spaces: Record<string, Space>;
	fontSize: number;
}

export const ground = {
	id: 'floor-1',
	label: m.map_floor_1_label,
	alt: m.map_floor_1_alt,
	viewBox: '150 140 610 700',
	fontSize: 22,
	walls: [
		'M196 153 H406 V387',
		'M196 153 V434 H261',
		'M197 387 H277',
		'M159 434 V487 H374',
		'M322 387 H704 V491 H729',
		'M729 543 H704 V762 H729',
		'M729 812 H704 V826 H604',
		'M553 826 H452 V542 H342',
		'M452 387 V455',
		'M494 491 V426 H547',
		'M611 426 H665 V491'
	].join(' '),
	pillars: [
		{ x: 403, y: 482, w: 10, h: 10 },
		{ x: 444, y: 482, w: 10, h: 10 },
		{ x: 489, y: 484, w: 12, h: 12 },
		{ x: 540, y: 484, w: 10, h: 12 },
		{ x: 612, y: 484, w: 10, h: 12 },
		{ x: 660, y: 484, w: 12, h: 12 }
	],
	stairs: [
		{ x: 456, y: 427, w: 38, h: 24 },
		{ x: 547, y: 427, w: 64, h: 28 },
		{ x: 556, y: 480, w: 54, h: 16 },
		{ x: 669, y: 427, w: 32, h: 24 },
		{ x: 688, y: 494, w: 16, h: 42 },
		{ x: 688, y: 770, w: 16, h: 42 },
		{ x: 222, y: 442, w: 24, h: 40 }
	],
	wells: [],
	columns: [
		[501, 537, 6],
		[656, 537, 6]
	],
	captions: [],
	spaces: {
		entrance: { x: 552, y: 796, w: 52, h: 26 },
		'main-hall': { x: 491, y: 551, w: 178, h: 233 },
		'north-stairs': { x: 558, y: 396, w: 40, h: 28 },
		'east-stairs': { x: 711, y: 494, w: 30, h: 42 },
		'south-stairs': { x: 711, y: 771, w: 30, h: 42 },
		'east-booth': { x: 617, y: 434, w: 40, h: 57 },
		'west-booth': { x: 501, y: 434, w: 40, h: 57 },
		'hall-door': { x: 342, y: 494, w: 33, h: 42 },
		'lobby-booth': { x: 370, y: 396, w: 74, h: 48 },
		cafe: { x: 211, y: 171, w: 173, h: 203 },
		restroom: { x: 202, y: 396, w: 49, h: 33 },
		backstage: { x: 176, y: 442, w: 35, h: 39 }
	}
} satisfies VenuePlan;

export const upper = {
	id: 'floor-2-3',
	label: m.map_floor_2_3_label,
	alt: m.map_floor_2_3_alt,
	viewBox: '45 50 835 740',
	fontSize: 28,
	walls: [
		'M54 343 H119 V202 H831 V329 H870',
		'M54 407 H115 V682 H54',
		'M54 743 H115 V780 H831 V396 H870',
		'M449 202 V336',
		'M449 332 H751',
		'M449 396 V652',
		'M449 704 V780',
		'M449 704 H517',
		'M511 396 V509',
		'M511 604 V704',
		'M529 59 H831 V177 H529 Z'
	].join(' '),
	pillars: [
		...[401, 461, 521, 582, 650, 708].flatMap((y) => [
			{ x: 167, y, w: 12, h: 11 },
			{ x: 377, y, w: 12, h: 11 }
		]),
		{ x: 507, y: 549, w: 9, h: 12 }
	],
	stairs: [
		{ x: 172, y: 209, w: 39, h: 48 },
		{ x: 347, y: 209, w: 39, h: 48 },
		{ x: 126, y: 259, w: 43, h: 75 },
		{ x: 388, y: 259, w: 55, h: 75 },
		{ x: 678, y: 337, w: 51, h: 58 },
		{ x: 678, y: 707, w: 51, h: 68 },
		{ x: 176, y: 721, w: 35, h: 47 },
		{ x: 354, y: 721, w: 36, h: 47 },
		{ x: 546, y: 125, w: 44, h: 38 },
		{ x: 769, y: 125, w: 46, h: 38 }
	],
	wells: [
		{ x: 172, y: 259, w: 214, h: 57 },
		{ x: 517, y: 336, w: 159, h: 64 },
		{ x: 517, y: 704, w: 159, h: 75 }
	],
	columns: [[672, 556, 34]],
	captions: [{ x: 680, y: 84, text: m.map_point_on_floor_3 }],
	spaces: {
		'north-stage': { x: 219, y: 379, w: 118, h: 39 },
		'central-hall': { x: 219, y: 423, w: 118, h: 266 },
		'west-gallery': { x: 126, y: 413, w: 36, h: 266 },
		'north-door': { x: 77, y: 352, w: 33, h: 49 },
		'south-door': { x: 77, y: 691, w: 33, h: 50 },
		'east-gallery-north': { x: 397, y: 413, w: 41, h: 97 },
		'west-stairs': { x: 126, y: 708, w: 48, h: 61 },
		'east-stairs': { x: 393, y: 708, w: 47, h: 61 },
		'north-alcove': { x: 219, y: 318, w: 118, h: 31 },
		'south-alcove': { x: 219, y: 723, w: 118, h: 46 },
		corridor: { x: 457, y: 640, w: 47, h: 61 },
		'east-hall': { x: 724, y: 495, w: 85, h: 111 },
		'east-gallery-south': { x: 396, y: 533, w: 40, h: 102 },
		'south-booth': { x: 528, y: 614, w: 185, h: 85 },
		'central-booth': { x: 528, y: 405, w: 183, h: 86 },
		'north-west-booth': { x: 528, y: 224, w: 139, h: 87 },
		'north-east-booth': { x: 676, y: 224, w: 138, h: 87 },
		restroom: { x: 835, y: 340, w: 40, h: 48 },
		'third-west': { x: 607, y: 96, w: 70, h: 68, floor: m.map_point_on_floor_3 },
		'third-east': { x: 681, y: 96, w: 70, h: 68, floor: m.map_point_on_floor_3 }
	}
} satisfies VenuePlan;
