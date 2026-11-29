<script lang="ts">
	import { asset } from '$app/paths';
	import { page } from '$app/state';
	import ArrowLeft from '@lucide/svelte/icons/arrow-left';

	import type { CurrentUserDto } from '#lib/api/generated/index.js';

	import { Button } from '#lib/components/ui/button/index.js';
	import { tabHref } from '#lib/utils/nav.js';
	import { resolvePath } from '#lib/utils/paths.js';

	import NotificationBell from './NotificationBell.svelte';

	let pageTitle = $derived(page.data.title);
	let back = $derived(page.data.back);
	let isHome = $derived(page.route.id === '/(app)');

	interface Props {
		user: CurrentUserDto | null;
		lastSearches: Readonly<Record<string, string>>;
	}

	let { user, lastSearches }: Props = $props();
	let actions = $derived(page.data.actions?.filter((action) => action.visibleFor?.(user) ?? true));
</script>

<header
	class="flex items-center justify-between gap-2 bg-background/80 px-4 py-2.5 pt-[calc(0.625rem+env(safe-area-inset-top))] select-none [-webkit-touch-callout:none] sm:px-6 md:px-0 reduced-transparency:bg-background"
>
	<div class="flex min-h-11 min-w-0 flex-1 items-center gap-1">
		{#if back}
			<Button
				href={tabHref(back.href, lastSearches)}
				variant="ghost"
				size="icon"
				class="-ml-2"
				aria-label={back.label}
			>
				<ArrowLeft class="size-5" />
			</Button>
		{/if}
		{#if pageTitle && !back}
			<h1
				class={[
					'text-headline wrap-anywhere text-primary-600 dark:text-primary-200',
					isHome && 'flex items-center gap-2'
				]}
			>
				{#if isHome}
					<!-- Show the square emblem at the left edge of the festival wordmark. -->
					<img
						src={asset('icons/wordmark.svg')}
						width="32"
						height="32"
						alt=""
						class="size-8 shrink-0 object-cover object-left"
					/>
				{/if}
				{pageTitle}
			</h1>
		{/if}
	</div>

	{#each actions ?? [] as action (action.href)}
		<Button href={resolvePath(action.href)} variant="ghost" size="icon" aria-label={action.label}>
			<action.icon class="size-5" />
		</Button>
	{/each}

	{#if user}
		<svelte:boundary>
			<NotificationBell />
			{#snippet failed()}{/snippet}
		</svelte:boundary>
	{/if}
</header>
