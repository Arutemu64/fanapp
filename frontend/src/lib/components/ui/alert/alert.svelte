<script lang="ts" module>
	import { tv, type VariantProps } from 'tailwind-variants';

	export const alertVariants = tv({
		base: "grid gap-0.5 rounded-lg border px-4 py-3 text-left text-sm has-data-[slot=alert-action]:relative has-data-[slot=alert-action]:pr-18 has-[>svg]:grid-cols-[auto_1fr] has-[>svg]:gap-x-2.5 *:[svg]:row-span-2 *:[svg]:translate-y-0.5 *:[svg]:text-current *:[svg:not([class*='size-'])]:size-4 group/alert relative w-full",
		variants: {
			variant: {
				default: 'bg-card text-card-foreground',
				destructive:
					'bg-card text-destructive *:data-[slot=alert-description]:text-destructive/90 *:[svg]:text-current',
				// Deviates from upstream: tinted status notices need full-opacity text.
				// At 90% opacity, light-mode contrast falls to 3.8:1, below the 4.5:1 minimum.
				success:
					'border-success/30 bg-success/10 text-success *:data-[slot=alert-description]:text-success',
				warning:
					'border-warning/30 bg-warning/10 text-warning *:data-[slot=alert-description]:text-warning',
				info: 'border-info/30 bg-info/10 text-info *:data-[slot=alert-description]:text-info'
			}
		},
		defaultVariants: {
			variant: 'default'
		}
	});

	export type AlertVariant = VariantProps<typeof alertVariants>['variant'];
</script>

<script lang="ts">
	import type { HTMLAttributes } from 'svelte/elements';

	import { cn, type WithElementRef } from '#lib/utils.js';

	let {
		ref = $bindable(null),
		class: className,
		variant = 'default',
		children,
		...restProps
	}: WithElementRef<HTMLAttributes<HTMLDivElement>> & {
		variant?: AlertVariant;
	} = $props();

	// Deviates from upstream: only errors should interrupt screen readers by default.
	// https://developer.mozilla.org/en-US/docs/Web/Accessibility/ARIA/Reference/Roles/status_role
	const role = $derived(variant === 'destructive' ? 'alert' : 'status');
</script>

<div
	bind:this={ref}
	data-slot="alert"
	{role}
	class={cn(alertVariants({ variant }), className)}
	{...restProps}
>
	{@render children?.()}
</div>
