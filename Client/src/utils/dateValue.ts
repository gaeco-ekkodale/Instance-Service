// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/*
 * Dates and times are stored and sent in ISO 8601: YYYY-MM-DD and hh:mm or hh:mm:ss, which is
 * also what the native date and time inputs work in. Only the display follows the locale of
 * the browser. Values imported before may still be in DD.MM.YYYY, so reading accepts that too.
 */

const ISO_DATE = /^(\d{4})-(\d{2})-(\d{2})/;
const GERMAN_DATE = /^(\d{1,2})\.(\d{1,2})\.(\d{4})$/;
const ISO_TIME = /^(\d{2}):(\d{2})(?::(\d{2}))?/;

// Formatted in UTC, so the calendar day and the time of day never shift with the time zone.
const dateFormat = new Intl.DateTimeFormat(undefined, { dateStyle: 'medium', timeZone: 'UTC' });
const timeFormat = new Intl.DateTimeFormat(undefined, { timeStyle: 'short', timeZone: 'UTC' });
const timeWithSecondsFormat = new Intl.DateTimeFormat(undefined, { timeStyle: 'medium', timeZone: 'UTC' });

const asText = (value: unknown): string => (typeof value === 'string' ? value.trim() : '');

/**
 * The date as YYYY-MM-DD. Accepts ISO, also with a time part, and the legacy DD.MM.YYYY;
 * anything else yields an empty string.
 */
export const toIsoDate = (value: unknown): string => {
	const text = asText(value);

	const iso = ISO_DATE.exec(text);
	if (iso) return `${iso[1]}-${iso[2]}-${iso[3]}`;

	const german = GERMAN_DATE.exec(text);
	if (german) return `${german[3]}-${german[2].padStart(2, '0')}-${german[1].padStart(2, '0')}`;

	return '';
};

/** A stored date in the locale of the browser. A value that is no date is shown as is. */
export const formatDate = (value: unknown): string => {
	const iso = ISO_DATE.exec(toIsoDate(value));
	if (!iso) return asText(value);

	return dateFormat.format(Date.UTC(Number(iso[1]), Number(iso[2]) - 1, Number(iso[3])));
};

/** A stored time of day in the locale of the browser. A value that is no time is shown as is. */
export const formatTime = (value: unknown): string => {
	const time = ISO_TIME.exec(asText(value));
	if (!time) return asText(value);

	const seconds = Number(time[3] ?? 0);
	const format = seconds ? timeWithSecondsFormat : timeFormat;
	return format.format(Date.UTC(1970, 0, 1, Number(time[1]), Number(time[2]), seconds));
};
