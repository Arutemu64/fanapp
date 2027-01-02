<script setup lang="ts">
import { SearchX } from '@lucide/vue';
import { usePreferredReducedMotion, useTitle } from '@vueuse/core';
import { RadioGroupItem, RadioGroupRoot } from 'reka-ui';
import { computed, shallowRef, useTemplateRef } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { maps } from '#lib/data/maps.js';
import { m } from '#lib/paraglide/messages.js';
import { trackEvent } from '#lib/services/analytics.js';
import { queryGetter } from '#lib/utils/queryParams.js';
import { createSearchIndex } from '#lib/utils/search.js';

import EmptyState from '../components/EmptyState.vue';
import SearchInput from '../components/SearchInput.vue';
import FloorPlan from '../map/FloorPlan.vue';
import { buildMapSelectionQuery, type MapSelection, parseMapSelection } from '../map/mapSelection';

useTitle(m.document_title({ title: m.nav_map() }));

const route = useRoute();
const router = useRouter();
const reducedMotion = usePreferredReducedMotion();
const planEl = useTemplateRef<HTMLElement>('plan');

type MapEntry = (typeof maps)[number];
type MapPoint = MapEntry['points'][number];

interface Place {
	entry: MapEntry;
	point: MapPoint;
}

const selection = computed(() => parseMapSelection(queryGetter(route.query)));
const floorId = computed(() => selection.value.floorId);
const selectedId = computed(() => selection.value.placeId);

const currentMap = computed(() => maps.find((entry) => entry.id === floorId.value));
const selectedPoint = computed(() =>
	currentMap.value?.points.find((point) => point.id === selectedId.value)
);

const searchIndex = createSearchIndex(
	maps.flatMap((entry) => entry.points.map((point) => ({ entry, point }))),
	({ point }: Place) => [point.name(), point.number]
);
const placeCount = maps.reduce((count, entry) => count + entry.points.length, 0);

const searchQuery = shallowRef('');
const isSearching = computed(() => searchQuery.value.trim().length > 0);
const searchResults = computed(() => searchIndex.filter(searchQuery.value));
const floorPlaces = computed<Place[]>(() => {
	const current = currentMap.value;
	if (!current) return [];
	return current.points.map((point) => ({ entry: current, point }));
});
const listedPlaces = computed(() => (isSearching.value ? searchResults.value : floorPlaces.value));
const placeRows = computed(() =>
	listedPlaces.value.map((place) => ({
		place,
		selected: place.point.id === selectedId.value,
		floor: floorLabel(place)
	}))
);
const resultsSummary = computed(() =>
	m.results_shown_of({ count: searchResults.value.length, total: placeCount })
);

function select(next: MapSelection) {
	void router.replace(`/map${buildMapSelectionQuery(next)}`);
}

function setFloor(id: unknown) {
	if (typeof id !== 'string' || !id || id === floorId.value) return;
	select({ floorId: id, placeId: null });
}

function selectFromPlan(id: string) {
	if (selectedId.value !== id) trackEvent('map-place-select', { source: 'plan' });
	select({ floorId: floorId.value, placeId: selectedId.value === id ? null : id });
}

function floorLabel(place: Place): string | undefined {
	if (place.point.floor) return place.point.floor();
	if (isSearching.value) return place.entry.label();
	return undefined;
}

function selectFromList(event: MouseEvent, place: Place) {
	const deselects = place.point.id === selectedId.value;
	if (!deselects) trackEvent('map-place-select', { source: 'list' });
	select({ floorId: place.entry.id, placeId: deselects ? null : place.point.id });
	if (event.detail === 0) return;
	planEl.value?.scrollIntoView({
		block: 'nearest',
		behavior: reducedMotion.value === 'reduce' ? 'auto' : 'smooth'
	});
}
</script>

<template>
	<div v-if="currentMap" class="flex flex-col gap-4 wrap-anywhere">
		<RadioGroupRoot
			:model-value="floorId"
			:aria-label="m.map_floor_switch_label()"
			class="inline-flex w-full flex-wrap rounded-xl border bg-card p-1 sm:w-auto sm:self-start"
			@update:model-value="setFloor"
		>
			<RadioGroupItem
				v-for="entry in maps"
				:key="entry.id"
				:value="entry.id"
				class="min-h-11 grow rounded-lg px-2 text-sm font-medium transition-colors focus-visible:ring-2 focus-visible:ring-ring focus-visible:outline-none data-[state=checked]:bg-primary/12 data-[state=checked]:font-semibold data-[state=checked]:text-primary-800 data-[state=unchecked]:text-muted-foreground data-[state=unchecked]:hover:bg-accent dark:data-[state=checked]:bg-primary/20 dark:data-[state=checked]:text-primary-300"
			>
				{{ entry.label() }}
			</RadioGroupItem>
		</RadioGroupRoot>

		<div class="grid grid-cols-1 items-start gap-4 lg:grid-cols-[3fr_2fr]">
			<div ref="plan" class="flex flex-col gap-3 lg:sticky lg:top-20">
				<FloorPlan :map="currentMap" :selected-id="selectedId" @select="selectFromPlan" />

				<p
					role="status"
					aria-live="polite"
					class="flex min-h-11 flex-wrap items-center gap-3 rounded-2xl border bg-card px-4 py-2"
				>
					<template v-if="selectedPoint">
						<span
							class="flex size-7 shrink-0 items-center justify-center rounded-md bg-primary text-sm font-semibold text-primary-foreground tabular-nums"
						>
							{{ selectedPoint.number }}
						</span>
						<span class="grow font-medium">{{ selectedPoint.name() }}</span>
						<span v-if="selectedPoint.floor" class="shrink-0 text-sm text-muted-foreground">{{
							selectedPoint.floor()
						}}</span>
					</template>
					<span v-else class="text-sm text-muted-foreground">{{ m.map_pick_hint() }}</span>
				</p>
			</div>

			<section aria-labelledby="map-where" class="flex flex-col gap-2">
				<h2 id="map-where" class="px-1 text-section">{{ m.map_where_heading() }}</h2>
				<SearchInput
					v-model="searchQuery"
					name="map_search"
					:label="m.map_search_label()"
					:placeholder="m.map_search_placeholder()"
				/>
				<p
					role="status"
					aria-live="polite"
					class="px-1 text-xs text-muted-foreground"
					:class="{ 'sr-only': !isSearching }"
				>
					<template v-if="isSearching">{{ resultsSummary }}</template>
				</p>

				<div v-if="placeRows.length > 0" class="panel overflow-clip">
					<ol class="divide-y divide-border">
						<li v-for="row in placeRows" :key="row.place.point.id">
							<button
								type="button"
								:aria-pressed="row.selected"
								class="flex min-h-11 w-full flex-wrap items-center gap-2 px-3 py-2.5 text-start transition-colors hover:bg-muted/70 focus-visible:outline-2 focus-visible:-outline-offset-2 focus-visible:outline-ring"
								:class="{ 'bg-primary/10': row.selected }"
								@click="selectFromList($event, row.place)"
							>
								<span
									class="flex size-7 shrink-0 items-center justify-center rounded-md text-sm font-semibold tabular-nums"
									:class="
										row.selected
											? 'bg-primary text-primary-foreground'
											: 'bg-muted text-muted-foreground'
									"
								>
									{{ row.place.point.number }}
								</span>
								<span class="min-w-0 grow basis-24">{{ row.place.point.name() }}</span>
								<span v-if="row.floor" class="shrink-0 text-sm text-muted-foreground">{{
									row.floor
								}}</span>
							</button>
						</li>
					</ol>
				</div>
				<EmptyState
					v-else
					:icon="SearchX"
					:title="m.common_nothing_found()"
					:message="m.map_search_try_other()"
				/>
			</section>
		</div>
	</div>
</template>
