// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/** Asks before leaving, e.g. a page with unsaved changes; calls `proceed` when the user agrees. */
type LeaveGuard = (proceed: () => void) => void

let current: LeaveGuard | null = null

/**
 * Registers the guard of the view shown; returns the function that removes it. One view at a
 * time is shown, so one guard suffices.
 */
export const setLeaveGuard = (guard: LeaveGuard) => {
	current = guard
	return () => {
		if (current === guard) current = null
	}
}

/** Runs `proceed` right away, or after the shown view's guard agreed. */
export const requestLeave = (proceed: () => void) => (current ? current(proceed) : proceed())

/** A random id, also on hosts without a secure context, where crypto.randomUUID is missing. */
export const randomId = () =>
	typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
		? crypto.randomUUID()
		: `${Date.now().toString(36)}-${Math.random().toString(36).slice(2)}`
