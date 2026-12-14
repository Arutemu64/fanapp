<script lang="ts">
	import { createMutation, useQueryClient } from '@tanstack/svelte-query';
	import { untrack } from 'svelte';

	import {
		getVotingStatusQueryKey,
		setVotingTimeRangeMutation
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import { Button } from '#lib/components/ui/button/index.js';
	import * as Field from '#lib/components/ui/field/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import { Spinner } from '#lib/components/ui/spinner/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';
	import { eventTimeZone } from '#lib/utils/eventZone.svelte.js';
	import {
		fromEventDateTimeLocal,
		isEventLocalTime,
		toEventDateTimeLocal
	} from '#lib/utils/formatters.js';

	import ToolSection from '../../components/ToolSection.svelte';

	interface Props {
		startsAt: string | null;
		endsAt: string | null;
	}

	let { startsAt, endsAt }: Props = $props();
	const toastService = getToastService();
	const queryClient = useQueryClient();

	let votingStart = $state(untrack(() => toLocalInput(startsAt)));
	let votingEnd = $state(untrack(() => toLocalInput(endsAt)));
	const timeRangeMutation = createMutation(() => ({
		...setVotingTimeRangeMutation(),
		onSuccess: () => void queryClient.invalidateQueries({ queryKey: getVotingStatusQueryKey() })
	}));

	function toLocalInput(iso: string | null): string {
		if (!iso) return '';
		return toEventDateTimeLocal(iso);
	}

	function fromLocalInput(value: string): string | null {
		if (!value) return null;
		return fromEventDateTimeLocal(value);
	}

	function handleSave() {
		if (
			(votingStart && !isEventLocalTime(votingStart)) ||
			(votingEnd && !isEventLocalTime(votingEnd))
		) {
			toastService.add(m.event_time_invalid(), 'error');
			return;
		}
		timeRangeMutation.mutate(
			{
				body: {
					voting_starts_at: fromLocalInput(votingStart),
					voting_ends_at: fromLocalInput(votingEnd)
				}
			},
			{
				onSuccess: () => toastService.add(m.voting_period_saved(), 'success'),
				onError: (error) => toastService.error(error, m.voting_period_save_failed())
			}
		);
	}

	function handleClear() {
		votingStart = '';
		votingEnd = '';
		handleSave();
	}
</script>

<ToolSection title={m.voting_period_title()}>
	<p class="text-sm leading-5 text-muted-foreground">
		{m.voting_period_hint({ zone: eventTimeZone() ?? '' })}
	</p>

	<Field.FieldGroup class="grid gap-4 sm:grid-cols-2">
		<Field.Field>
			<Field.FieldLabel for="voting-start">{m.common_start()}</Field.FieldLabel>
			<Input
				id="voting-start"
				type="datetime-local"
				bind:value={votingStart}
				disabled={timeRangeMutation.isPending}
			/>
		</Field.Field>
		<Field.Field>
			<Field.FieldLabel for="voting-end">{m.common_end()}</Field.FieldLabel>
			<Input
				id="voting-end"
				type="datetime-local"
				bind:value={votingEnd}
				disabled={timeRangeMutation.isPending}
			/>
		</Field.Field>
	</Field.FieldGroup>

	<div class="flex flex-wrap gap-2">
		<Button type="button" disabled={timeRangeMutation.isPending} onclick={handleSave}>
			{#if timeRangeMutation.isPending}
				<Spinner data-icon="inline-start" />
			{/if}
			{m.common_save()}
		</Button>
		<Button
			type="button"
			variant="outline"
			disabled={timeRangeMutation.isPending || (!votingStart && !votingEnd)}
			onclick={handleClear}
		>
			{m.common_reset()}
		</Button>
	</div>
</ToolSection>
