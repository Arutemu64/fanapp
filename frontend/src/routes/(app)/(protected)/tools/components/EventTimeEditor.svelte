<script lang="ts">
	import type { Snippet } from 'svelte';

	import { createQuery } from '@tanstack/svelte-query';

	import { getDeployment } from '#lib/api/deployment.js';
	import { getPublicConfigOptions } from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import ErrorState from '#lib/components/ErrorState.svelte';
	import { Spinner } from '#lib/components/ui/spinner/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { eventTimeZone } from '#lib/utils/eventZone.svelte.js';

	let { children }: { children: Snippet } = $props();
	const config = createQuery(() => getPublicConfigOptions());
	let zone = $derived(eventTimeZone());
</script>

{#if zone && zone === getDeployment(config.data)?.timezone}
	<!-- Recreate wall-clock inputs if their timezone changes while open. -->
	{#key zone}
		{@render children()}
	{/key}
{:else if config.isFetching}
	<Spinner />
{:else}
	<ErrorState
		variant="inline"
		error={{ message: m.event_zone_unavailable() }}
		onRetry={() => void config.refetch()}
	/>
{/if}
