// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { InstanceService_Api_Dto_InstanceCard as InstanceCard } from '../../../../services/instance';
import type { StillCardDetails } from './stillDraw';

/** Cards read in one request, at most; the server takes 200. */
const CARD_BATCH = 100;
/** Quiet time after the view moved before the cards in it are read, in milliseconds. */
const CARD_DELAY = 150;
/** Cards kept at most; beyond, all are forgotten and read again as they come into view. */
const CARD_CACHE = 5000;

export interface StillCardLoader {
	/** The cards now in view; what is missing is read a moment later. */
	inView: (instanceIds: readonly string[]) => void;
	/** The instances as they are now: a changed instance is a new object, and its card is read anew. */
	setInstances: (instances: ReadonlyMap<string, unknown>) => void;
	stop: () => void;
}

/**
 * Reads the values the cards in view show, a batch at a time: never for all instances, as the
 * 57,000 of a large use case would cost far more than the few cards anyone looks at.
 */
export const createCardLoader = (
	read: (instanceIds: string[]) => Promise<InstanceCard[]>,
	show: (details: ReadonlyMap<string, StillCardDetails>) => void,
): StillCardLoader => {
	const details = new Map<string, StillCardDetails>();
	/** The instance object each card was read for. */
	const readFor = new Map<string, unknown>();
	const reading = new Set<string>();
	let wanted: readonly string[] = [];
	let instances: ReadonlyMap<string, unknown> = new Map();
	let timer: ReturnType<typeof setTimeout> | undefined;
	let stopped = false;

	const next = () => {
		if (stopped) return;
		const current = instances;
		const missing = wanted.filter(id => current.has(id) && !reading.has(id) && readFor.get(id) !== current.get(id)).slice(0, CARD_BATCH);
		if (missing.length === 0) return;
		missing.forEach(id => reading.add(id));
		read(missing)
			.then(found => {
				if (stopped) return;
				if (details.size > CARD_CACHE) {
					details.clear();
					readFor.clear();
				}
				const byId = new Map(found.map(card => [card.id ?? '', card]));
				missing.forEach(id => {
					const card = byId.get(id);
					if (!card) {
						details.delete(id);
						return;
					}
					details.set(id, {
						filled: card.filled ?? 0,
						total: card.total ?? 0,
						values: (card.values ?? []).map(value => ({ name: value.name ?? '', value: value.value ?? '' })),
					});
				});
				show(details);
			})
			.catch(() => {
				// The cards show without values; they are read again once their instance changes.
			})
			.finally(() => {
				missing.forEach(id => {
					reading.delete(id);
					readFor.set(id, current.get(id));
				});
				next();
			});
	};

	const schedule = () => {
		if (stopped) return;
		clearTimeout(timer);
		timer = setTimeout(next, CARD_DELAY);
	};

	return {
		inView: ids => {
			wanted = ids;
			schedule();
		},
		setInstances: next => {
			instances = next;
			schedule();
		},
		stop: () => {
			stopped = true;
			clearTimeout(timer);
		},
	};
};
