<script setup lang="ts">
import { computed } from 'vue';

import type { maps } from '#lib/data/maps.js';

import { WALL_WIDTH } from '#lib/data/maps.js';

const { map, selectedId } = defineProps<{
	map: (typeof maps)[number];
	selectedId: string | null;
}>();

const emit = defineEmits<{
	select: [id: string];
}>();

const plan = computed(() => map.plan);
</script>

<template>
	<svg
		:viewBox="plan.viewBox"
		role="img"
		:aria-label="map.alt()"
		class="h-auto w-full rounded-2xl border bg-muted p-2 select-none"
	>
		<defs>
			<pattern
				:id="`stairs-${map.id}`"
				width="6"
				height="6"
				patternUnits="userSpaceOnUse"
				class="stroke-muted-foreground/60"
			>
				<line x1="0" y1="3" x2="6" y2="3" stroke-width="1.5" />
			</pattern>
		</defs>

		<rect
			v-for="(stair, index) in plan.stairs"
			:key="`stair-${index}`"
			:x="stair.x"
			:y="stair.y"
			:width="stair.w"
			:height="stair.h"
			:fill="`url(#stairs-${map.id})`"
		/>

		<g v-for="(well, index) in plan.wells" :key="`well-${index}`" class="stroke-muted">
			<rect
				:x="well.x"
				:y="well.y"
				:width="well.w"
				:height="well.h"
				class="fill-foreground/55"
				stroke-width="1"
			/>
			<path
				:d="`M${well.x} ${well.y} l${well.w} ${well.h} m0 ${-well.h} l${-well.w} ${well.h}`"
				stroke-width="1"
			/>
		</g>

		<path
			:d="plan.walls"
			fill="none"
			:stroke-width="WALL_WIDTH"
			stroke-linecap="square"
			class="stroke-foreground/55"
		/>

		<rect
			v-for="(pillar, index) in plan.pillars"
			:key="`pillar-${index}`"
			:x="pillar.x"
			:y="pillar.y"
			:width="pillar.w"
			:height="pillar.h"
			class="fill-foreground/55"
		/>

		<circle
			v-for="([cx, cy, r], index) in plan.columns"
			:key="`column-${index}`"
			:cx="cx"
			:cy="cy"
			:r="r"
			class="fill-foreground/55"
		/>

		<text
			v-for="(caption, index) in plan.captions"
			:key="`caption-${index}`"
			:x="caption.x"
			:y="caption.y"
			text-anchor="middle"
			dominant-baseline="central"
			:font-size="plan.fontSize * 0.7"
			class="fill-muted-foreground font-semibold"
		>
			{{ caption.text() }}
		</text>

		<!-- eslint-disable-next-line vuejs-accessibility/click-events-have-key-events, vuejs-accessibility/no-static-element-interactions -- keyboard selection uses the companion place list -->
		<g
			v-for="(zone, index) in plan.zones"
			:key="`zone-${index}`"
			:data-point="zone.number"
			:data-selected="zone.id === selectedId ? '' : undefined"
			class="cursor-pointer"
			@click="emit('select', zone.id)"
		>
			<rect
				:x="zone.x"
				:y="zone.y"
				:width="zone.w"
				:height="zone.h"
				rx="4"
				:stroke-width="zone.id === selectedId ? 2.5 : 1.5"
				:class="
					zone.id === selectedId ? 'fill-primary stroke-foreground' : 'fill-card stroke-border'
				"
			/>
			<text
				:x="zone.x + zone.w / 2"
				:y="zone.y + zone.h / 2"
				text-anchor="middle"
				dominant-baseline="central"
				:font-size="plan.fontSize"
				class="font-bold tabular-nums"
				:class="zone.id === selectedId ? 'fill-primary-foreground' : 'fill-foreground'"
			>
				{{ zone.number }}
			</text>
		</g>
	</svg>
</template>
