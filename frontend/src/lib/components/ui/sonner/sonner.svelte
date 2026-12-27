<script lang="ts">
	import CircleCheckIcon from '@lucide/svelte/icons/circle-check';
	import InfoIcon from '@lucide/svelte/icons/info';
	import Loader2Icon from '@lucide/svelte/icons/loader-2';
	import OctagonXIcon from '@lucide/svelte/icons/octagon-x';
	import TriangleAlertIcon from '@lucide/svelte/icons/triangle-alert';
	import { Toaster as Sonner, type ToasterProps as SonnerProps } from 'svelte-sonner';

	// Deviates from upstream: Russian copy comes from Paraglide messages.
	import { m } from '#lib/paraglide/messages.js';
	import { getThemeService } from '#lib/services/theme.svelte.js';

	let { ...restProps }: SonnerProps = $props();
	const theme = getThemeService();

	// Deviates from upstream: use the app theme, swipe gestures, close badge and status icons.
	// toasts.svelte.ts places pushes below the top bar and feedback above the bottom nav.
	const offset = {
		top: 'var(--toast-top-offset)',
		bottom: 'var(--toast-bottom-offset)',
		left: '1.5rem',
		right: '1.5rem'
	};
	const mobileOffset = {
		top: 'var(--toast-top-offset)',
		bottom: 'var(--toast-bottom-offset)',
		left: '1rem',
		right: '1rem'
	};

	const swipeDirections: SonnerProps['swipeDirections'] = ['top', 'right', 'bottom', 'left'];

	const toastOptions = {
		actionButtonStyle: 'background: var(--color-primary); color: var(--color-primary-foreground);'
	};
	const toasterStyle = [
		'--normal-bg: var(--color-popover);',
		'--normal-text: var(--color-popover-foreground);',
		'--normal-border: var(--color-border);',
		'--toast-close-button-start: unset;',
		'--toast-close-button-end: 0;',
		'--toast-close-button-transform: translate(35%, -35%);'
	].join(' ');
</script>

<Sonner
	theme={theme.mode}
	class="toaster group"
	position="bottom-center"
	{offset}
	{mobileOffset}
	containerAriaLabel={m.toast_container_label()}
	closeButtonAriaLabel={m.common_close()}
	{toastOptions}
	{swipeDirections}
	style={toasterStyle}
	{...restProps}
>
	{#snippet loadingIcon()}
		<Loader2Icon class="size-4 animate-spin" />
	{/snippet}
	{#snippet successIcon()}
		<CircleCheckIcon class="size-4 text-success" />
	{/snippet}
	{#snippet errorIcon()}
		<OctagonXIcon class="size-4 text-destructive" />
	{/snippet}
	{#snippet infoIcon()}
		<InfoIcon class="size-4 text-info" />
	{/snippet}
	{#snippet warningIcon()}
		<TriangleAlertIcon class="size-4 text-warning" />
	{/snippet}
</Sonner>
