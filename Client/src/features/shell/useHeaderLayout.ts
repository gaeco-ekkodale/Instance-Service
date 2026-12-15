// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useState } from 'react'

/** How much the header shows: everything, compact controls, or the view's controls on a row of their own. */
export type HeaderLayout = 'wide' | 'compact' | 'narrow'

const LAYOUTS: readonly HeaderLayout[] = ['wide', 'compact', 'narrow']

/** The width the items of the row take side by side: everything but the spacer, with margins, gaps and padding. */
const neededWidth = (row: HTMLElement) => {
	const style = getComputedStyle(row)
	const gap = Number.parseFloat(style.columnGap) || 0
	const padding = (Number.parseFloat(style.paddingLeft) || 0) + (Number.parseFloat(style.paddingRight) || 0)
	const items = [...row.children].filter((child): child is HTMLElement => child instanceof HTMLElement)
	const widths = items.reduce((sum, item) => {
		if (item.dataset['spacer']) return sum
		const margins = getComputedStyle(item)
		return sum + item.offsetWidth + (Number.parseFloat(margins.marginLeft) || 0) + (Number.parseFloat(margins.marginRight) || 0)
	}, 0)
	return widths + gap * Math.max(0, items.length - 1) + padding
}

/**
 * The widest layout whose items fit into the header row, measured rather than guessed from the
 * width: the items differ by view and by what is unsaved or being applied. What a layout needed is
 * kept, so the row only goes back to a wider layout once that fits again; once the items shrink,
 * the wider layouts are tried anew. Follows the width of the app, not of the window.
 *
 * @param row - The header row; its items are its children, a spacer marked with data-spacer, and
 *   it names the layout it is rendered in as data-layout.
 */
export const useHeaderLayout = (row: HTMLElement | null): HeaderLayout => {
	const [layout, setLayout] = useState<HeaderLayout>('wide')

	useEffect(() => {
		if (!row) return

		const needed = new Map<HeaderLayout, number>()
		const fit = () => {
			const shown = row.dataset['layout'] as HeaderLayout | undefined
			if (shown && shown !== 'narrow') {
				const width = neededWidth(row)
				const before = needed.get(shown)
				if (before !== undefined && width < before) LAYOUTS.slice(0, LAYOUTS.indexOf(shown)).forEach(wider => needed.delete(wider))
				needed.set(shown, width)
			}
			const available = row.clientWidth
			setLayout(LAYOUTS.find(candidate => candidate === 'narrow' || (needed.get(candidate) ?? 0) <= available) ?? 'narrow')
		}

		// The row for its width, its items for theirs; items come and go, as the unsaved changes do.
		const sizes = new ResizeObserver(fit)
		const watch = () => {
			sizes.disconnect()
			sizes.observe(row)
			;[...row.children].forEach(child => sizes.observe(child))
		}
		// Narrow, the wider layouts are not measured; an item gone may make room for them.
		const items = new MutationObserver(records => {
			if (row.dataset['layout'] === 'narrow' && records.some(record => record.removedNodes.length > 0)) needed.clear()
			watch()
		})
		items.observe(row, { childList: true })
		watch()

		return () => {
			items.disconnect()
			sizes.disconnect()
		}
	}, [row])

	return layout
}
