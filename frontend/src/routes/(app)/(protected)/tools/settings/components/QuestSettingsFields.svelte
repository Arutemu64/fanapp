<script lang="ts">
	import * as Field from '#lib/components/ui/field/index.js';
	import { Input } from '#lib/components/ui/input/index.js';
	import { Switch } from '#lib/components/ui/switch/index.js';
	import { m } from '#lib/paraglide/messages.js';

	import type { SettingsForm } from '../settingsForm.svelte.js';

	import ToolSection from '../../components/ToolSection.svelte';
	import { QUEST_CANCEL_WINDOW_LIMIT, QUEST_MAX_AWARD_LIMIT } from '../settingsValidation';

	let { form, disabled }: { form: SettingsForm; disabled: boolean } = $props();
</script>

<ToolSection title={m.quest_title()}>
	<Field.FieldGroup class="gap-4">
		<Field.Field orientation="horizontal">
			<Field.FieldContent>
				<Field.FieldLabel for="quest-enabled">
					{m.settings_quest_enabled_label()}
				</Field.FieldLabel>
				<Field.FieldDescription>{m.settings_quest_enabled_hint()}</Field.FieldDescription>
			</Field.FieldContent>
			<Switch
				id="quest-enabled"
				bind:checked={form.questEnabled}
				{disabled}
				onCheckedChange={() => (form.submitError = '')}
			/>
		</Field.Field>

		<Field.Field data-invalid={form.errors.questMaxAward ? true : undefined}>
			<Field.FieldLabel for="quest-max-award">{m.settings_quest_max_label()}</Field.FieldLabel>
			<Input
				id="quest-max-award"
				name="quest_max_award"
				type="number"
				min="1"
				max={QUEST_MAX_AWARD_LIMIT}
				step="1"
				inputmode="numeric"
				autocomplete="off"
				bind:value={form.questMaxAward}
				{disabled}
				oninput={() => form.edit('questMaxAward')}
				onblur={() => form.touch('questMaxAward')}
				aria-invalid={form.errors.questMaxAward ? true : undefined}
			/>
			{#if form.errors.questMaxAward}
				<Field.FieldError>{form.errors.questMaxAward}</Field.FieldError>
			{:else}
				<Field.FieldDescription>{m.settings_quest_max_hint()}</Field.FieldDescription>
			{/if}
		</Field.Field>

		<Field.Field data-invalid={form.errors.questCancelWindow ? true : undefined}>
			<Field.FieldLabel for="quest-cancel-window">
				{m.settings_quest_window_label()}
			</Field.FieldLabel>
			<Input
				id="quest-cancel-window"
				name="quest_cancel_window_minutes"
				type="number"
				min="0"
				max={QUEST_CANCEL_WINDOW_LIMIT}
				step="1"
				inputmode="numeric"
				autocomplete="off"
				bind:value={form.questCancelWindow}
				{disabled}
				oninput={() => form.edit('questCancelWindow')}
				onblur={() => form.touch('questCancelWindow')}
				aria-invalid={form.errors.questCancelWindow ? true : undefined}
			/>
			{#if form.errors.questCancelWindow}
				<Field.FieldError>{form.errors.questCancelWindow}</Field.FieldError>
			{:else}
				<Field.FieldDescription>{m.settings_quest_window_hint()}</Field.FieldDescription>
			{/if}
		</Field.Field>
	</Field.FieldGroup>
</ToolSection>
