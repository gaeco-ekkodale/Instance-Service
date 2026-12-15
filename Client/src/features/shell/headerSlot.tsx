// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { ReactNode, useMemo, useState } from 'react'
import { HeaderSlotContext } from './headerSlotContext'
import { useHeaderLayout } from './useHeaderLayout'

/**
 * Lets a view put its controls into the header while it keeps their state: the graph's search,
 * grouping, colours and filter belong to the graph, but sit in the one bar at the top.
 */
export const HeaderSlotProvider = ({ children }: Readonly<{ children: ReactNode }>) => {
	const [slot, setSlot] = useState<HTMLElement | null>(null)
	const [header, setHeader] = useState<HTMLElement | null>(null)
	const layout = useHeaderLayout(header)
	const value = useMemo(() => ({ slot, setSlot, setHeader, layout }), [slot, layout])
	return <HeaderSlotContext.Provider value={value}>{children}</HeaderSlotContext.Provider>
}
