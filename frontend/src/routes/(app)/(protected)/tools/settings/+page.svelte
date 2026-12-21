<script lang="ts">
	import { createMutation, useQueryClient } from '@tanstack/svelte-query';
	import { untrack } from 'svelte';

	import {
		getPublicConfigQueryKey,
		getSettingsQueryKey,
		updateSettingsMutation
	} from '#lib/api/generated/@tanstack/svelte-query.gen.js';
	import FormError from '#lib/components/FormError.svelte';
	import SectionIntro from '#lib/components/SectionIntro.svelte';
	import { Button } from '#lib/components/ui/button/index.js';
	import { Spinner } from '#lib/components/ui/spinner/index.js';
	import { m } from '#lib/paraglide/messages.js';
	import { getToastService } from '#lib/services/toasts.svelte.js';
	import { offlineWriteGate } from '#lib/utils/offlineAction.js';

	import type { PageProps } from './$types';

	import FestivalSettingsFields from './components/FestivalSettingsFields.svelte';
	import QuestSettingsFields from './components/QuestSettingsFields.svelte';
	import { SettingsForm } from './settingsForm.svelte.js';
	import { buildSettingsPayload } from './settingsPayload';

	let { data }: PageProps = $props();
	const toastService = getToastService();
	const queryClient = useQueryClient();

	const saveMutation = createMutation(() => ({
		...updateSettingsMutation(),
		onSuccess: () => {
			void queryClient.invalidateQueries({ queryKey: getSettingsQueryKey() });
			void queryClient.invalidateQueries({ queryKey: getPublicConfigQueryKey() });
		}
	}));
	const form = untrack(() => new SettingsForm(data.settings));
	const offlineGate = offlineWriteGate();

	function handleSubmit(event: Event) {
		event.preventDefault();
		const submitted = form.submit();
		if (!submitted) return;
		saveMutation.mutate(
			{ body: buildSettingsPayload(submitted, form.festEngineChanged) },
			{
				onSuccess: () => {
					form.saved(submitted);
					toastService.add(m.settings_saved(), 'success');
				},
				onError: (error) => form.failed(error)
			}
		);
	}
</script>

<svelte:head>
	<title>{m.document_title({ title: m.tool_settings() })}</title>
</svelte:head>

<SectionIntro description={m.settings_description()} />

<form
	novalidate
	class="mx-auto flex w-full max-w-2xl flex-col gap-5"
	onsubmit={offlineGate.guard(handleSubmit)}
>
	<FormError message={form.submitError} />

	<FestivalSettingsFields {form} disabled={saveMutation.isPending} />
	<QuestSettingsFields {form} disabled={saveMutation.isPending} />
	<Button
		type="submit"
		class="w-full sm:w-auto"
		disabled={saveMutation.isPending || !form.hasChanges}
		aria-disabled={offlineGate.blocked}
	>
		{#if saveMutation.isPending}
			<Spinner data-icon="inline-start" />
			{m.common_saving()}
		{:else}
			{m.common_save()}
		{/if}
	</Button>
</form>
