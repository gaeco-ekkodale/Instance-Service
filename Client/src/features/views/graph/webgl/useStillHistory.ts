// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback, useMemo, useRef, useState } from 'react'
import { notify } from '../../../progress/progressBoard'

/** A step that can be taken back and taken again. */
export interface HistoryStep {
	/** What was done, as the notice after undoing and redoing names it. */
	label: string
	undo: () => void | Promise<void>
	redo: () => void | Promise<void>
}

interface Stacks {
	done: readonly HistoryStep[]
	undone: readonly HistoryStep[]
}

/** Steps kept at most. */
const MAX_STEPS = 100
const EMPTY: Stacks = { done: [], undone: [] }

/**
 * Undo and redo of the workspace, in memory for as long as the graph is shown. A step that fails
 * on the server is dropped, together with everything before it.
 */
export const useStillHistory = () => {
	const [stacks, setStacks] = useState<Stacks>(EMPTY)
	// The callbacks read the stacks from here, so that two steps in a row see each other.
	const current = useRef<Stacks>(EMPTY)
	const busy = useRef(false)
	const commit = useCallback((next: Stacks) => {
		current.current = next
		setStacks(next)
	}, [])

	const push = useCallback(
		(step: HistoryStep) => commit({ done: [...current.current.done.slice(-(MAX_STEPS - 1)), step], undone: [] }),
		[commit],
	)

	const move = useCallback(
		async (backwards: boolean) => {
			const from = backwards ? current.current.done : current.current.undone
			const step = from[from.length - 1]
			if (!step || busy.current) return
			busy.current = true
			const verb = backwards ? 'Undone' : 'Redone'
			try {
				await (backwards ? step.undo() : step.redo())
				// A step pushed meanwhile has started anew from there: the step is no longer redone.
				const { done, undone } = current.current
				const pushedMeanwhile = backwards && done[done.length - 1] !== step
				commit(
					backwards
						? { done: done.filter(other => other !== step), undone: pushedMeanwhile ? undone : [...undone, step] }
						: { done: [...done, step], undone: undone.filter(other => other !== step) },
				)
				notify({ severity: 'success', title: `${verb}: ${step.label}` })
			} catch {
				const { done, undone } = current.current
				commit(backwards ? { done: done.slice(done.indexOf(step) + 1), undone } : { done, undone: [] })
				notify({ severity: 'error', title: `Could not ${backwards ? 'undo' : 'redo'}: ${step.label}` })
			} finally {
				busy.current = false
			}
		},
		[commit],
	)

	const undo = useCallback(() => move(true), [move])
	/** Undoes the step, as the button of its notice does, only while nothing was done after it. */
	const undoStep = useCallback(
		(step: HistoryStep) => {
			const { done } = current.current
			if (done[done.length - 1] === step) void move(true)
			else notify({ severity: 'info', title: `Undo the later steps first, with Ctrl+Z: ${step.label}` })
		},
		[move],
	)
	const redo = useCallback(() => move(false), [move])
	const clear = useCallback(() => commit(EMPTY), [commit])

	return useMemo(
		() => ({
			push,
			undo,
			undoStep,
			redo,
			clear,
			nextUndo: stacks.done[stacks.done.length - 1]?.label,
			nextRedo: stacks.undone[stacks.undone.length - 1]?.label,
		}),
		[push, undo, undoStep, redo, clear, stacks],
	)
}
