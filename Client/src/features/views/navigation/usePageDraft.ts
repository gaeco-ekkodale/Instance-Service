// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useQuery } from '@tanstack/react-query'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { notify } from '../../progress/progressBoard'
import {
	ApiError,
	InstancesService,
	InstanceService_Api_Dto_RelationOutcomeStatus as RelationOutcomeStatus,
	InstanceService_Api_Dto_RelationSkipReason as RelationSkipReason,
	InstanceService_Domain_Models_Enums_Direction as Direction,
	InstanceService_Domain_Models_Navigation_RelationDirection as RelationDirection,
	NavigationService,
	RelationsService,
	type InstanceService_Api_Services_LockState as LockState,
} from '../../../services/instance'
import { apiErrorMessage } from '../../../utils/apiErrorMessage'
import { graphWrites } from '../../graphWrites/graphWrites'
import { randomId } from '../../instances/leaveGuard'

/** Field key of the element's name, next to the property ids. */
export const NAME_FIELD = '__name'

/** A relation between two existing elements. */
export interface RelationRef {
	subjectId: string
	predicateUri: string
	objectId: string
	/** The name of the other element, shown while a link is not saved yet. */
	label?: string
}

/** An element created in a relation tab, saved together with its relation to the page's element. */
export interface CreateDraft {
	tempId: string
	classificationId: string
	predicateUri: string
	/** Direction from the page's element: outgoing means page element -predicate-> new element. */
	direction: RelationDirection
	values: Record<string, string>
}

export const relationKey = (relation: RelationRef) => `${relation.subjectId}|${relation.predicateUri}|${relation.objectId}`

const sameRelation = (a: RelationRef, b: RelationRef) => relationKey(a) === relationKey(b)

export const skipReasonText: Record<string, string> = {
	[RelationSkipReason.Forbidden]: 'Your rights do not allow this change.',
	[RelationSkipReason.NotFound]: 'The element or the relation no longer exists.',
	[RelationSkipReason.Invalid]: 'An element cannot be related to itself.',
}

const lockedMessage = (error: unknown) => {
	if (error instanceof ApiError && error.status === 409) {
		const body = error.body as { userName?: string; expiresAt?: string } | undefined
		const until = body?.expiresAt ? new Date(body.expiresAt).toLocaleTimeString() : ''
		return `Being edited by ${body?.userName ?? 'another user'}${until ? ` until ${until}` : ''}.`
	}
	return undefined
}

/** Drops a key from a record, keeping the record when it does not have it. */
const without = <T,>(record: Record<string, T>, key: string) => {
	if (!(key in record)) return record
	const next = { ...record }
	delete next[key]
	return next
}

/**
 * All unsaved changes of one page of the navigation view: values in the list and the Info tab,
 * new elements, links and unlinks. Saved at once; what can be sent is sent to the event router, the
 * rest stays in the draft marked with the reason. A sent value stays shown as pending until the
 * router's state of the element arrives. The first change of an element locks it for the user,
 * every further change extends the lock; saving, discarding or leaving the page releases it.
 */
export function usePageDraft(useCaseId: string | null, pageInstanceId: string | null) {
	const [values, setValues] = useState<Record<string, Record<string, string>>>({})
	// The version each changed element had when its first value was changed: what the edit is based on.
	const [versions, setVersions] = useState<Record<string, number | undefined>>({})
	// Values sent and not yet applied by the event router, shown instead of the stored ones.
	const [sent, setSent] = useState<Record<string, Record<string, string>>>({})
	const [creates, setCreates] = useState<CreateDraft[]>([])
	const [links, setLinks] = useState<RelationRef[]>([])
	const [unlinks, setUnlinks] = useState<RelationRef[]>([])
	const [errors, setErrors] = useState<Record<string, string>>({})
	const [ownLocks, setOwnLocks] = useState<Record<string, LockState>>({})
	const [isSaving, setIsSaving] = useState(false)

	// Ids whose lock is to be taken or extended with the next request; changes come in bursts.
	const pendingLocks = useRef(new Set<string>())
	const lockTimer = useRef<ReturnType<typeof setTimeout> | undefined>(undefined)
	// The page the draft belongs to, and the locks the user holds, as of the last commit: read by
	// requests that finish later and by the release when the page is left.
	const pageRef = useRef(pageInstanceId)
	const locksRef = useRef<string[]>([])
	const savingRef = useRef(false)

	const cancelPendingLocks = () => {
		clearTimeout(lockTimer.current)
		pendingLocks.current.clear()
	}

	const flushLocks = useCallback(async () => {
		const ids = [...pendingLocks.current]
		pendingLocks.current.clear()
		if (!useCaseId || ids.length === 0) return
		const page = pageRef.current
		try {
			const states = await NavigationService.acquireLocks(useCaseId, { instanceIds: ids })
			// The page was left meanwhile: the locks taken for it go back at once.
			if (pageRef.current !== page) {
				const own = states.filter(state => state.isOwn).map(state => state.instanceId!)
				if (own.length) NavigationService.releaseLocks(useCaseId, { instanceIds: own }).catch(() => undefined)
				return
			}
			setOwnLocks(current => {
				const next = { ...current }
				states.forEach(state => {
					if (state.isOwn && state.instanceId) next[state.instanceId] = state
				})
				return next
			})
			const taken = states.filter(state => !state.isOwn)
			if (taken.length)
				setErrors(current => ({
					...current,
					...Object.fromEntries(taken.map(state => [state.instanceId!, `Being edited by ${state.userName}.`])),
				}))
		} catch {
			// The save reports a lock held by someone else; the lock itself is a convenience here.
		}
	}, [useCaseId])

	const touch = useCallback(
		(instanceId: string) => {
			pendingLocks.current.add(instanceId)
			clearTimeout(lockTimer.current)
			lockTimer.current = setTimeout(flushLocks, 600)
		},
		[flushLocks],
	)

	const release = useCallback(
		(ids: string[]) => {
			if (!useCaseId || ids.length === 0) return
			NavigationService.releaseLocks(useCaseId, { instanceIds: ids }).catch(() => undefined)
			setOwnLocks(current => Object.fromEntries(Object.entries(current).filter(([id]) => !ids.includes(id))))
		},
		[useCaseId],
	)

	const clear = useCallback(() => {
		setValues({})
		setVersions({})
		setCreates([])
		setLinks([])
		setUnlinks([])
		setErrors({})
	}, [])

	// Leaving the page (another element, another view) gives the locks back. Declared before the
	// effect that tracks the locks, so its cleanup still sees the ones of the page being left.
	useEffect(() => {
		pageRef.current = pageInstanceId
		const pending = pendingLocks.current
		return () => {
			clearTimeout(lockTimer.current)
			pending.clear()
			if (useCaseId && locksRef.current.length)
				NavigationService.releaseLocks(useCaseId, { instanceIds: locksRef.current }).catch(() => undefined)
		}
	}, [useCaseId, pageInstanceId])
	useEffect(() => {
		locksRef.current = Object.keys(ownLocks)
	}, [ownLocks])

	// A new page starts with an empty draft.
	const [draftPage, setDraftPage] = useState(pageInstanceId)
	if (draftPage !== pageInstanceId) {
		setDraftPage(pageInstanceId)
		clear()
		setOwnLocks({})
	}

	/**
	 * Changes a value of an element in the draft; `stored` is its value as loaded, `version` the
	 * version of the element as loaded, which the edit is based on.
	 */
	const setValue = useCallback(
		(instanceId: string, field: string, value: string, stored: string, version?: number) => {
			setValues(current => {
				const fields = { ...current[instanceId] }
				if (value === stored) delete fields[field]
				else fields[field] = value
				const next = { ...current }
				if (Object.keys(fields).length) next[instanceId] = fields
				else delete next[instanceId]
				return next
			})
			setVersions(current => (instanceId in current ? current : { ...current, [instanceId]: version }))
			setErrors(current => without(current, instanceId))
			touch(instanceId)
		},
		[touch],
	)

	const addCreate = useCallback((draft: Omit<CreateDraft, 'tempId' | 'values'>) => {
		const tempId = `new-${randomId()}`
		setCreates(current => [...current, { ...draft, tempId, values: {} }])
		return tempId
	}, [])

	const setCreateValue = useCallback((tempId: string, field: string, value: string) => {
		setCreates(current => current.map(draft => (draft.tempId === tempId ? { ...draft, values: { ...draft.values, [field]: value } } : draft)))
	}, [])

	const removeCreate = useCallback((tempId: string) => setCreates(current => current.filter(draft => draft.tempId !== tempId)), [])

	const link = useCallback((relation: RelationRef) => {
		setUnlinks(current => current.filter(other => !sameRelation(other, relation)))
		setLinks(current => (current.some(other => sameRelation(other, relation)) ? current : [...current, relation]))
	}, [])

	const unlink = useCallback((relation: RelationRef) => {
		setLinks(current => current.filter(other => !sameRelation(other, relation)))
		setUnlinks(current => (current.some(other => sameRelation(other, relation)) ? current : [...current, relation]))
	}, [])

	const restore = useCallback((relation: RelationRef) => {
		setUnlinks(current => current.filter(other => !sameRelation(other, relation)))
		setLinks(current => current.filter(other => !sameRelation(other, relation)))
	}, [])

	const count =
		Object.values(values).reduce((sum, fields) => sum + Object.keys(fields).length, 0) + creates.length + links.length + unlinks.length

	const discard = useCallback(() => {
		cancelPendingLocks()
		release(locksRef.current)
		clear()
	}, [clear, release])

	/** Drops everything of elements that no longer exist, e.g. after they were deleted. */
	const forget = useCallback((ids: string[]) => {
		const gone = new Set(ids)
		const touches = (relation: RelationRef) => gone.has(relation.subjectId) || gone.has(relation.objectId)
		setValues(current => Object.fromEntries(Object.entries(current).filter(([id]) => !gone.has(id))))
		setLinks(current => current.filter(relation => !touches(relation)))
		setUnlinks(current => current.filter(relation => !touches(relation)))
		setErrors(current => Object.fromEntries(Object.entries(current).filter(([key]) => !gone.has(key))))
		ids.forEach(id => pendingLocks.current.delete(id))
		setOwnLocks(current => Object.fromEntries(Object.entries(current).filter(([id]) => !gone.has(id))))
	}, [])

	/** Sends the draft; returns how many changes could not be sent and stay in the draft. */
	const save = useCallback(async (): Promise<number> => {
		if (!useCaseId || !pageInstanceId || count === 0 || savingRef.current) return 0
		savingRef.current = true
		cancelPendingLocks()
		setIsSaving(true)
		const failed: Record<string, string> = {}
		const savedValues: Record<string, Record<string, string>> = {}

		// Values: only the changed ones, keyed by property id, based on the version as loaded.
		for (const [instanceId, fields] of Object.entries(values)) {
			try {
				const { [NAME_FIELD]: name, ...properties } = fields
				const response = await InstancesService.updateInstance(useCaseId, instanceId, { name, properties, version: versions[instanceId] })
				savedValues[instanceId] = fields
				setSent(current => ({ ...current, [instanceId]: { ...current[instanceId], ...fields } }))
				graphWrites.track(response, {
					instanceIds: [instanceId],
					onSettled: () => setSent(current => without(current, instanceId)),
				})
			} catch (error) {
				failed[instanceId] = lockedMessage(error) ?? apiErrorMessage(error, 'The values could not be saved.')
			}
		}

		// New elements, each with its relation to the page's element.
		const createdIds = new Set<string>()
		for (const draft of creates) {
			try {
				const { [NAME_FIELD]: name, ...properties } = draft.values
				const response = await InstancesService.createInstance(useCaseId, {
					name: name ?? '',
					classificationId: draft.classificationId,
					properties: Object.fromEntries(Object.entries(properties).filter(([, value]) => value !== '')),
					relation: {
						predicateUri: draft.predicateUri,
						instanceId: pageInstanceId,
						direction: draft.direction === RelationDirection.Outgoing ? Direction.From : Direction.To,
					},
				})
				graphWrites.track(response, { instanceIds: [pageInstanceId] })
				createdIds.add(draft.tempId)
			} catch (error) {
				failed[draft.tempId] = apiErrorMessage(error, 'The element could not be created.')
			}
		}

		// Links and unlinks in one batch, reported per relation; those skipped stay in the draft.
		const sentRelations = new Set([...links, ...unlinks].map(relationKey))
		if (links.length || unlinks.length) {
			try {
				const strip = ({ subjectId, predicateUri, objectId }: RelationRef) => ({ subjectId, predicateUri, objectId })
				const result = await RelationsService.applyRelationChanges(useCaseId, { remove: unlinks.map(strip), create: links.map(strip) })
				for (const outcome of result.relations ?? []) {
					if (outcome.status !== RelationOutcomeStatus.Skipped) continue
					const relation = { subjectId: outcome.subjectId!, predicateUri: outcome.predicateUri!, objectId: outcome.objectId! }
					failed[relationKey(relation)] = skipReasonText[outcome.reason ?? ''] ?? 'The relation could not be changed.'
					sentRelations.delete(relationKey(relation))
				}
				graphWrites.track(result, { instanceIds: [...new Set([...links, ...unlinks].map(relation => relation.subjectId))] })
			} catch (error) {
				sentRelations.clear()
				const message = apiErrorMessage(error, 'The relations could not be changed.')
				;[...links, ...unlinks].forEach(relation => (failed[relationKey(relation)] = message))
			}
		}

		// What was sent leaves the draft; what was typed meanwhile, or failed, stays.
		setValues(current => {
			const next: Record<string, Record<string, string>> = {}
			for (const [instanceId, fields] of Object.entries(current)) {
				const saved = savedValues[instanceId] ?? {}
				const left = Object.fromEntries(Object.entries(fields).filter(([field, value]) => saved[field] !== value))
				if (Object.keys(left).length) next[instanceId] = left
			}
			return next
		})
		setVersions(current => Object.fromEntries(Object.entries(current).filter(([id]) => !savedValues[id])))
		setCreates(current => current.filter(draft => !createdIds.has(draft.tempId)))
		setLinks(current => current.filter(relation => !sentRelations.has(relationKey(relation))))
		setUnlinks(current => current.filter(relation => !sentRelations.has(relationKey(relation))))
		setErrors(failed)
		setIsSaving(false)
		savingRef.current = false

		release(locksRef.current.filter(id => !(id in failed)))

		const failures = Object.keys(failed).length
		if (failures)
			notify({
				severity: 'warning',
				title: 'Saved what was valid',
				detail: `${failures} change${failures === 1 ? '' : 's'} could not be saved and stay marked.`,
			})
		else notify({ severity: 'success', title: 'Changes saved; they show once they are applied' })
		return failures
	}, [useCaseId, pageInstanceId, count, values, versions, creates, links, unlinks, release])

	/** The earliest end of the user's own locks, for the timer. */
	const lockExpiresAt = useMemo(() => {
		const ends = Object.values(ownLocks).map(state => (state.expiresAt ? Date.parse(state.expiresAt) : Infinity))
		return ends.length ? Math.min(...ends) : undefined
	}, [ownLocks])

	return {
		values,
		creates,
		links,
		unlinks,
		errors,
		count,
		isSaving,
		lockExpiresAt,
		/** The value of a field as changed in the draft, or sent and not yet applied; undefined otherwise. */
		getValue: (instanceId: string, field: string) => values[instanceId]?.[field] ?? sent[instanceId]?.[field],
		setValue,
		addCreate,
		setCreateValue,
		removeCreate,
		link,
		unlink,
		restore,
		isUnlinked: (relation: RelationRef) => unlinks.some(other => sameRelation(other, relation)),
		save,
		discard,
		forget,
	}
}

export type PageDraft = ReturnType<typeof usePageDraft>

/**
 * The active locks among elements, refreshed every 20 seconds, so a list shows who edits what.
 */
export function useLocks(useCaseId: string | null, instanceIds: string[]) {
	const ids = useMemo(() => [...new Set(instanceIds)].filter(Boolean).sort(), [instanceIds])
	const { data } = useQuery({
		queryKey: ['navLocks', useCaseId, ids],
		queryFn: () => NavigationService.getLocks(useCaseId!, { instanceIds: ids }),
		enabled: !!useCaseId && ids.length > 0,
		refetchInterval: 20_000,
	})
	return useMemo(() => new Map((data ?? []).map(state => [state.instanceId ?? '', state])), [data])
}
