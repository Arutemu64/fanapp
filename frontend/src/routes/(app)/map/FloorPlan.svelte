<script lang="ts">
	import type { maps } from '#lib/data/maps.js';

	import { WALL_WIDTH } from '#lib/data/maps.js';

	interface Props {
		map: (typeof maps)[number];
		selectedNumber: number | null;
		onSelect: (number: number) => void;
	}

	let { map, selectedNumber, onSelect }: Props = $props();
	let plan = $derived(map.plan);
</script>

<svg
	viewBox={plan.viewBox}
	role="img"
	aria-label={map.alt()}
	class="h-auto w-full rounded-2xl border bg-muted p-2 select-none"
>
	<defs>
		<pattern
			id="stairs-{map.id}"
			width="6"
			height="6"
			patternUnits="userSpaceOnUse"
			class="stroke-muted-foreground/60"
		>
			<line x1="0" y1="3" x2="6" y2="3" stroke-width="1.5" />
		</pattern>
	</defs>

	{#each plan.stairs as stair, index (index)}
		<rect x={stair.x} y={stair.y} width={stair.w} height={stair.h} fill="url(#stairs-{map.id})" />
	{/each}

	{#each plan.wells as well, index (index)}
		<g class="stroke-muted">
			<rect
				x={well.x}
				y={well.y}
				width={well.w}
				height={well.h}
				class="fill-foreground/55"
				stroke-width="1"
			/>
			<path
				d="M{well.x} {well.y} l{well.w} {well.h} m0 {-well.h} l{-well.w} {well.h}"
				stroke-width="1"
			/>
		</g>
	{/each}

	<path
		d={plan.walls}
		fill="none"
		stroke-width={WALL_WIDTH}
		stroke-linecap="square"
		class="stroke-foreground/55"
	/>
	{#each plan.pillars as pillar, index (index)}
		<rect x={pillar.x} y={pillar.y} width={pillar.w} height={pillar.h} class="fill-foreground/55" />
	{/each}
	{#each plan.columns as [cx, cy, r], index (index)}
		<circle {cx} {cy} {r} class="fill-foreground/55" />
	{/each}

	{#each plan.captions as caption, index (index)}
		<text
			x={caption.x}
			y={caption.y}
			text-anchor="middle"
			dominant-baseline="central"
			font-size={plan.fontSize * 0.7}
			class="fill-muted-foreground font-semibold"
		>
			{caption.text()}
		</text>
	{/each}

	{#each plan.zones as zone, index (index)}
		{const isSelected = $derived(zone.point === selectedNumber)}
		<!-- svelte-ignore a11y_click_events_have_key_events, a11y_no_static_element_interactions -->
		<g
			data-point={zone.point}
			data-selected={isSelected || undefined}
			onclick={() => onSelect(zone.point)}
			class="cursor-pointer"
		>
			<rect
				x={zone.x}
				y={zone.y}
				width={zone.w}
				height={zone.h}
				rx="4"
				stroke-width={isSelected ? 2.5 : 1.5}
				class={[isSelected ? 'fill-primary stroke-foreground' : 'fill-card stroke-border']}
			/>
			<text
				x={zone.x + zone.w / 2}
				y={zone.y + zone.h / 2}
				text-anchor="middle"
				dominant-baseline="central"
				font-size={plan.fontSize}
				class={[
					'font-bold tabular-nums',
					isSelected ? 'fill-primary-foreground' : 'fill-foreground'
				]}
			>
				{zone.point}
			</text>
		</g>
	{/each}
</svg>
