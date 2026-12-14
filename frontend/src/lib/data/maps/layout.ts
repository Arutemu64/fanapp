import { m } from '#lib/paraglide/messages.js';

import type { Space, VenuePlan } from './venue';

import { ground, upper } from './venue';

interface PlaceFor<T extends VenuePlan> {
	id: string;
	number: number;
	name: () => string;
	spaces: ((keyof T['spaces'] & string) | Space)[];
}

export interface Layout {
	plan: VenuePlan;
	places: PlaceFor<VenuePlan>[];
}

// See docs/frontend.md for moves, new booths and shared links.
const groundPlaces = [
	{ id: 'main-entrance', number: 1, name: m.map_place_main_entrance, spaces: ['entrance'] },
	{ id: 'market', number: 2, name: m.map_place_market, spaces: ['main-hall'] },
	{
		id: 'stairs-up',
		number: 3,
		name: m.map_place_stairs_up,
		spaces: ['north-stairs', 'east-stairs', 'south-stairs']
	},
	{ id: 'merch', number: 4, name: m.map_place_merch, spaces: ['east-booth'] },
	{ id: 'autosushi', number: 5, name: m.map_place_autosushi, spaces: ['west-booth'] },
	{ id: 'auditorium-entry', number: 6, name: m.map_place_auditorium_entry, spaces: ['hall-door'] },
	{ id: 'donatov', number: 7, name: m.map_place_donatov, spaces: ['lobby-booth'] },
	{ id: 'cafe', number: 8, name: m.map_place_cafe, spaces: ['cafe'] },
	{ id: 'womens-restroom', number: 9, name: m.map_place_womens_restroom, spaces: ['restroom'] },
	{ id: 'backstage', number: 10, name: m.map_place_backstage, spaces: ['backstage'] }
] satisfies PlaceFor<typeof ground>[];

const upperPlaces = [
	{ id: 'guests', number: 1, name: m.map_place_guests, spaces: ['north-stage'] },
	{ id: 'artist-alley', number: 2, name: m.map_place_artist_alley, spaces: ['central-hall'] },
	{ id: 'exhibition', number: 3, name: m.map_place_exhibition, spaces: ['west-gallery'] },
	{
		id: 'auditorium-doors',
		number: 4,
		name: m.map_place_auditorium_doors,
		spaces: ['north-door', 'south-door']
	},
	{ id: 'fandoms', number: 5, name: m.map_place_fandoms, spaces: ['east-gallery-north'] },
	{
		id: 'stairs-third',
		number: 6,
		name: m.map_place_stairs_third,
		spaces: ['west-stairs', 'east-stairs']
	},
	{
		id: 'photo-zone',
		number: 7,
		name: m.map_place_photo_zone,
		spaces: ['north-alcove', 'south-alcove', 'corridor', 'east-hall']
	},
	{ id: 'ouroboros', number: 8, name: m.map_place_ouroboros, spaces: ['east-gallery-south'] },
	{ id: 'korean-center', number: 9, name: m.map_place_korean_center, spaces: ['south-booth'] },
	{ id: 'maid', number: 10, name: m.map_place_maid, spaces: ['central-booth'] },
	{
		id: 'fighting-games',
		number: 11,
		name: m.map_place_fighting_games,
		spaces: ['north-west-booth']
	},
	{ id: 'rhythm-games', number: 12, name: m.map_place_rhythm_games, spaces: ['north-east-booth'] },
	{ id: 'mens-restroom', number: 13, name: m.map_place_mens_restroom, spaces: ['restroom'] },
	{ id: 'red-corner', number: 14, name: m.map_place_red_corner, spaces: ['third-west'] },
	{ id: 'just-dance', number: 15, name: m.map_place_just_dance, spaces: ['third-east'] }
] satisfies PlaceFor<typeof upper>[];

export const layout: Layout[] = [
	{ plan: ground, places: groundPlaces },
	{ plan: upper, places: upperPlaces }
];
