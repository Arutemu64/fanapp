import { expect, it } from 'vitest';

import { m } from '#lib/paraglide/messages.js';

import { SettingsForm } from './settingsForm.svelte.js';

const settings = {
	festival_starts_at: '2026-10-17T07:00:00Z',
	festival_ends_at: '2026-10-17T17:00:00Z',
	quest_enabled: true,
	quest_max_award: 20,
	quest_cancel_window_minutes: 5
};

it('updates a visible end-date error when only the start changes', () => {
	const form = new SettingsForm(settings);
	const original = form.festivalStart;
	form.festivalStart = form.festivalEnd;
	expect(form.errors.festivalEnd).toBe('');
	form.touch('festivalEnd');
	expect(form.errors.festivalEnd).toBe(m.error_invalid_festival_time_range());
	form.festivalStart = original;
	expect(form.errors.festivalEnd).toBe('');
	expect(form.hasChanges).toBe(false);
});

it('validates both sections before saving and keeps the submitted values as the baseline', () => {
	const form = new SettingsForm(settings);
	form.questMaxAward = undefined;
	form.festivalEnd = '';
	expect(form.submit()).toBeNull();
	expect(form.errors.questMaxAward).toBeTruthy();
	expect(form.errors.festivalEnd).toBeTruthy();
	form.questMaxAward = 30;
	form.festivalEnd = '2026-10-20T20:00';
	const submitted = form.submit();
	if (!submitted) throw new Error('Expected valid settings');
	expect(form.hasChanges).toBe(true);
	form.saved(submitted);
	expect(form.hasChanges).toBe(false);
	form.questEnabled = false;
	expect(form.hasChanges).toBe(true);
});
