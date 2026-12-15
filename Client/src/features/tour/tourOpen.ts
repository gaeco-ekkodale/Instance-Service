// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useSyncExternalStore } from 'react'

let open = false
const listeners = new Set<() => void>()

/** Called by the tour whenever its panel opens or closes. */
export const setTourOpen = (next: boolean) => {
	if (next === open) return
	open = next
	listeners.forEach(listener => listener())
}

const subscribe = (listener: () => void) => {
	listeners.add(listener)
	return () => listeners.delete(listener)
}

/** Whether the tour's panel is open in the bottom right corner, where it covers what lies below. */
export const useIsTourOpen = () => useSyncExternalStore(subscribe, () => open)
