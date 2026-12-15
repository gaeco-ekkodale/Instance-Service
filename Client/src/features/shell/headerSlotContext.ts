// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { createContext, useContext } from 'react'
import type { HeaderLayout } from './useHeaderLayout'

interface HeaderSlot {
	/** The place in the header where the shown view puts its own controls. */
	slot: HTMLElement | null
	setSlot: (element: HTMLElement | null) => void
	/** The row of the header, measured for its layout. */
	setHeader: (element: HTMLElement | null) => void
	/** How much the header shows; the view's controls follow it. */
	layout: HeaderLayout
}

export const HeaderSlotContext = createContext<HeaderSlot>({ slot: null, setSlot: () => {}, setHeader: () => {}, layout: 'wide' })

export const useHeaderSlot = () => useContext(HeaderSlotContext)
