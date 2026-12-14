import { defineEnvVars } from '@sveltejs/kit/env';

const optionalPublic = {
	public: true,
	static: true,
	schema: (value: string | undefined) => value ?? ''
} as const;

export const variables = defineEnvVars({
	PUBLIC_SENTRY_DSN: optionalPublic,
	PUBLIC_SENTRY_ENVIRONMENT: optionalPublic,
	PUBLIC_SENTRY_TRACES_SAMPLE_RATE: optionalPublic,
	PUBLIC_UMAMI_SCRIPT_URL: optionalPublic,
	PUBLIC_UMAMI_WEBSITE_ID: optionalPublic,
	PUBLIC_SITE_URL: { public: true, static: true }
});
