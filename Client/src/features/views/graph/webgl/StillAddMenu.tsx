// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMemo } from 'react';
import { StillMenu, StillMenuItem, StillMenuSection } from './StillMenu';

/** One line of the menu: a class to create, and with which relation when one is being drawn. */
export interface AddEntry {
	key: string;
	classId: string;
	className: string;
	guidelineName: string;
	/** The relation to the instance a relation was started at, by name. */
	relationLabel?: string;
	/** Instances of the class in the graph already. */
	count: number;
	/** Its colour on the graph, when the graph holds instances of it. */
	swatch?: { fill: string; border: string };
}

interface StillAddMenuProps {
	/** Where it opens, in pixels of the graph. */
	point: { x: number; y: number };
	title: string;
	entries: readonly AddEntry[];
	/** Keys of the entries picked last, listed first. */
	recent: readonly string[];
	onPick: (entry: AddEntry) => void;
	onClose: () => void;
}

const NO_SWATCH = { fill: '#EEF0F4', border: '#C9CED6' };

/**
 * What to add where the user clicked: one group per guideline, so that classes of the same name
 * stay apart, the ones added last first.
 */
export function StillAddMenu({ point, title, entries, recent, onPick, onClose }: Readonly<StillAddMenuProps>) {
	const sections = useMemo((): StillMenuSection[] => {
		const item = (entry: AddEntry, inRecent: boolean): StillMenuItem => ({
			key: `${inRecent ? 'recent|' : ''}${entry.key}`,
			label: entry.className,
			secondary: [entry.relationLabel && `via ${entry.relationLabel}`, inRecent && entry.guidelineName].filter(Boolean).join(' · ') || undefined,
			swatch: entry.swatch ?? NO_SWATCH,
			meta: entry.count > 0 ? entry.count.toLocaleString() : undefined,
			onSelect: () => onPick(entry),
		});
		const byKey = new Map(entries.map(entry => [entry.key, entry]));
		const recentEntries = recent.flatMap(key => byKey.get(key) ?? []);
		const byGuideline = new Map<string, AddEntry[]>();
		entries.forEach(entry => {
			const list = byGuideline.get(entry.guidelineName);
			if (list) list.push(entry);
			else byGuideline.set(entry.guidelineName, [entry]);
		});
		return [
			{ title: 'Recent', items: recentEntries.map(entry => item(entry, true)) },
			...[...byGuideline]
				.sort(([a], [b]) => a.localeCompare(b))
				.map(([guideline, list]) => ({
					title: guideline,
					items: [...list]
						.sort((a, b) => a.className.localeCompare(b.className) || (a.relationLabel ?? '').localeCompare(b.relationLabel ?? ''))
						.map(entry => item(entry, false)),
				})),
		];
	}, [entries, recent, onPick]);

	return (
		<StillMenu
			point={point}
			title={title}
			sections={sections}
			searchPlaceholder="Search classes…"
			empty="Nothing may be added here."
			width={320}
			onClose={onClose}
		/>
	);
}
