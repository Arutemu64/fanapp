<script lang="ts">
	import { Separator as SeparatorPrimitive } from 'bits-ui';

	import { cn } from '#lib/utils.js';

	let {
		ref = $bindable(null),
		class: className,
		'data-slot': dataSlot = 'separator',
		...restProps
	}: SeparatorPrimitive.RootProps = $props();
</script>

<SeparatorPrimitive.Root
	bind:ref
	data-slot={dataSlot}
	class={cn(
		'shrink-0 bg-border data-[orientation=horizontal]:h-px data-[orientation=horizontal]:w-full data-[orientation=vertical]:w-px',
		// Deviates from upstream: vertical separators rely on the parent height.
		// TODO: switch to self-stretch after checking layouts with non-stretching parents.
		'data-[orientation=vertical]:h-full',
		className
	)}
	{...restProps}
/>
