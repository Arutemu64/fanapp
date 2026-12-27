<script lang="ts" module>
	// Deviates from upstream: ring-ring/50 falls short of WCAG 1.4.11 (about 2.4:1 vs 3:1).
	import type { HTMLAnchorAttributes, HTMLButtonAttributes } from 'svelte/elements';

	import { tv, type VariantProps } from 'tailwind-variants';

	import { cn, type WithElementRef } from '#lib/utils.js';

	export const buttonVariants = tv({
		// Deviates from upstream: aria-disabled lets offlineWriteGate explain offline limits on tap.
		// Deviates from upstream: rounded-full delays the visible corner change on press. A 26px radius avoids that.
		base: "rounded-4xl active:not-aria-[haspopup]:rounded-lg border border-transparent bg-clip-padding text-sm font-medium focus-visible:border-ring focus-visible:ring-3 focus-visible:ring-ring aria-invalid:border-destructive aria-invalid:ring-3 aria-invalid:ring-destructive/20 dark:aria-invalid:border-destructive/50 dark:aria-invalid:ring-destructive/40 [&_svg:not([class*='size-'])]:size-4 group/button inline-flex shrink-0 items-center justify-center whitespace-nowrap transition-[color,background-color,border-color,box-shadow,border-radius] duration-200 ease-out outline-none select-none disabled:pointer-events-none disabled:opacity-50 aria-disabled:cursor-not-allowed aria-disabled:opacity-50 [&_svg]:pointer-events-none [&_svg]:shrink-0",
		variants: {
			variant: {
				default: 'bg-primary text-primary-foreground hover:bg-primary/80',
				outline:
					'border-border bg-background shadow-xs hover:bg-muted hover:text-foreground aria-expanded:bg-muted aria-expanded:text-foreground dark:border-input dark:bg-input/30 dark:hover:bg-input/50',
				secondary:
					'bg-secondary text-secondary-foreground hover:bg-[color-mix(in_oklch,var(--secondary),var(--foreground)_5%)] aria-expanded:bg-secondary aria-expanded:text-secondary-foreground',
				ghost:
					'hover:bg-muted hover:text-foreground aria-expanded:bg-muted aria-expanded:text-foreground dark:hover:bg-muted/50',
				// Deviates from upstream: red-700 raises light-mode contrast on the tint from 4.0:1 to 5.4:1.
				destructive:
					'bg-destructive/10 text-red-700 dark:text-destructive hover:bg-destructive/20 focus-visible:border-destructive/40 focus-visible:ring-destructive/20 dark:bg-destructive/20 dark:hover:bg-destructive/30 dark:focus-visible:ring-destructive/40',
				// A tinted fill keeps repeated voting actions quieter than the primary button.
				tonal:
					'bg-primary/10 text-primary-700 hover:bg-primary/20 dark:bg-primary/15 dark:text-primary dark:hover:bg-primary/20',
				// Deviates from upstream: the schedule shows through outline buttons in dark mode.
				floating:
					'border-border/60 bg-background/85 shadow-lg shadow-black/5 backdrop-blur-lg backdrop-saturate-150 hover:bg-muted hover:text-foreground reduced-transparency:bg-background reduced-transparency:backdrop-blur-none',
				link: 'text-primary underline-offset-4 hover:underline'
			},
			size: {
				// Deviates from upstream: default buttons meet the 44px tap target. Reserve xs for desktop.
				// Deviates from upstream: Material 3 padding keeps labels clear of the curved ends.
				default: 'h-11 gap-2 px-4',
				xs: "h-6 gap-1 px-2.5 text-xs [&_svg:not([class*='size-'])]:size-3",
				sm: 'h-10 gap-2 px-4',
				lg: 'h-12 gap-2 px-5',
				icon: 'size-11',
				'icon-xs': "size-6 [&_svg:not([class*='size-'])]:size-3",
				'icon-sm': 'size-10',
				'icon-lg': 'size-12'
			}
		},
		defaultVariants: {
			variant: 'default',
			size: 'default'
		}
	});

	export type ButtonVariant = VariantProps<typeof buttonVariants>['variant'];
	export type ButtonSize = VariantProps<typeof buttonVariants>['size'];

	export type ButtonProps = WithElementRef<HTMLButtonAttributes> &
		WithElementRef<HTMLAnchorAttributes> & {
			variant?: ButtonVariant;
			size?: ButtonSize;
		};
</script>

<script lang="ts">
	let {
		class: className,
		variant = 'default',
		size = 'default',
		ref = $bindable(null),
		href = undefined,
		type = 'button',
		disabled,
		children,
		...restProps
	}: ButtonProps = $props();
</script>

{#if href}
	<a
		bind:this={ref}
		data-slot="button"
		class={cn(buttonVariants({ variant, size }), className)}
		href={disabled ? undefined : href}
		aria-disabled={disabled}
		role={disabled ? 'link' : undefined}
		tabindex={disabled ? -1 : undefined}
		{...restProps}
	>
		{@render children?.()}
	</a>
{:else}
	<button
		bind:this={ref}
		data-slot="button"
		class={cn(buttonVariants({ variant, size }), className)}
		{type}
		{disabled}
		{...restProps}
	>
		{@render children?.()}
	</button>
{/if}
