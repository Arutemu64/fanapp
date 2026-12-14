<script lang="ts">
	import { createQuery } from '@tanstack/svelte-query';

	import { getVotingDashboardOptions } from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import SectionIntro from '#lib/components/SectionIntro.svelte';
	import { m } from '#lib/paraglide/messages.js';

	import type { PageProps } from './$types';

	import EventTimeEditor from '../components/EventTimeEditor.svelte';
	import NominationSwitches from './components/NominationSwitches.svelte';
	import PrizeDraw from './components/PrizeDraw.svelte';
	import VotingPeriod from './components/VotingPeriod.svelte';

	let { data }: PageProps = $props();
	const dashboardQuery = createQuery(() => getVotingDashboardOptions());
	let dashboard = $derived(dashboardQuery.data ?? data.dashboard);
</script>

<svelte:head>
	<title>{m.document_title({ title: m.nav_voting() })}</title>
</svelte:head>

<SectionIntro description={m.voting_admin_description()} />

<div class="mx-auto flex w-full max-w-2xl flex-col gap-5">
	<EventTimeEditor>
		<VotingPeriod
			startsAt={data.dashboard.voting_starts_at}
			endsAt={data.dashboard.voting_ends_at}
		/>
	</EventTimeEditor>
	<PrizeDraw {dashboard} />
	<NominationSwitches nominations={dashboard.nominations} />
</div>
