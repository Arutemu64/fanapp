<script lang="ts">
	import type { Snippet } from 'svelte';
	import type { ComponentProps } from 'svelte';

	import XIcon from '@lucide/svelte/icons/x';
	import { Dialog as DialogPrimitive } from 'bits-ui';

	import { Button } from '#lib/components/ui/button/index.js';
	// Deviates from upstream: Paraglide supplies the Russian close button label.
	import { m } from '#lib/paraglide/messages.js';
	import { cn, type WithoutChildrenOrChild } from '#lib/utils.js';
	import { keyboardInset } from '#lib/utils/keyboardInset.js';

	import DialogOverlay from './dialog-overlay.svelte';
	import DialogPortal from './dialog-portal.svelte';

	let {
		ref = $bindable(null),
		class: className,
		portalProps,
		children,
		showCloseButton = true,
		...restProps
	}: WithoutChildrenOrChild<DialogPrimitive.ContentProps> & {
		portalProps?: WithoutChildrenOrChild<ComponentProps<typeof DialogPortal>>;
		children: Snippet;
		showCloseButton?: boolean;
	} = $props();

	// Deviates from upstream: below sm, the keyboard covers the fixed bottom sheet.
	// Lift the content with padding so the sheet stays anchored.
	let coveredByKeyboard = $state(0);
	let visibleHeight = $state(0);

	$effect(() => {
		const viewport = window.visualViewport;
		if (!ref || !viewport) return;

		const update = () => {
			coveredByKeyboard = keyboardInset(window.innerHeight, viewport);
			visibleHeight = viewport.height;
		};
		update();
		viewport.addEventListener('resize', update);
		viewport.addEventListener('scroll', update);
		return () => {
			viewport.removeEventListener('resize', update);
			viewport.removeEventListener('scroll', update);
			coveredByKeyboard = 0;
		};
	});

	let keyboardStyle = $derived(
		coveredByKeyboard > 0
			? `--keyboard-inset: ${coveredByKeyboard}px; --visible-height: ${visibleHeight}px`
			: undefined
	);
</script>

<DialogPortal {...portalProps}>
	<DialogOverlay />
	<DialogPrimitive.Content
		bind:ref
		data-slot="dialog-content"
		class={cn(
			'fixed z-50 flex w-full flex-col bg-popover p-6 text-sm text-popover-foreground ring-1 ring-foreground/10 outline-none data-open:animate-in data-closed:animate-out',
			// Match the iOS sheet easing curve used by Vaul.
			'max-sm:inset-x-0 max-sm:bottom-0 max-sm:max-h-[calc(100dvh-env(safe-area-inset-top)-2rem)] max-sm:rounded-t-2xl max-sm:pb-[calc(1.5rem+env(safe-area-inset-bottom))] max-sm:duration-250 max-sm:ease-[cubic-bezier(0.32,0.72,0,1)] max-sm:data-open:slide-in-from-bottom max-sm:data-closed:slide-out-to-bottom',
			// The keyboard covers the home indicator, so its inset replaces the safe area.
			coveredByKeyboard > 0 &&
				'max-sm:max-h-[calc(var(--visible-height)+var(--keyboard-inset)-1rem)] max-sm:pb-[calc(1.5rem+var(--keyboard-inset))]',
			'sm:top-1/2 sm:left-1/2 sm:max-h-[calc(100dvh-2rem)] sm:max-w-md sm:-translate-x-1/2 sm:-translate-y-1/2 sm:rounded-2xl sm:duration-100 sm:data-open:fade-in-0 sm:data-open:zoom-in-95 sm:data-closed:fade-out-0 sm:data-closed:zoom-out-95',
			className
		)}
		style={keyboardStyle}
		{...restProps}
	>
		<div class="-m-1 grid min-h-0 gap-6 overflow-y-auto overscroll-contain p-1">
			{@render children?.()}
		</div>
		{#if showCloseButton}
			<DialogPrimitive.Close data-slot="dialog-close">
				{#snippet child({ props })}
					<Button variant="ghost" class="absolute top-4 right-4" size="icon-sm" {...props}>
						<XIcon />
						<span class="sr-only">{m.common_close()}</span>
					</Button>
				{/snippet}
			</DialogPrimitive.Close>
		{/if}
	</DialogPrimitive.Content>
</DialogPortal>
