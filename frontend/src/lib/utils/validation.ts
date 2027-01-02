const EMAIL_REGEX = /^[^\s@]+@[^\s@]+\.[^\s@]+$/;

export function isValidEmail(value: string): boolean {
	if (!value) return false;
	return EMAIL_REGEX.test(value);
}

export function normalizeEmail(value: string): string {
	return value.trim().toLowerCase();
}
