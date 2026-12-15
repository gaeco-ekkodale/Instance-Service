// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback, useEffect, useState } from 'react'
import { useAuth } from 'react-oidc-context'
import type {
	InstanceService_Domain_Models_Navigation_PropertyFilter as PropertyFilter,
	InstanceService_Domain_Models_Navigation_RelationDirection as RelationDirection,
} from '../../../services/instance'
import type { Hierarchy } from './useHierarchy'

/** The relation a station was reached by, from the station before it. */
export interface Via {
	/** The tab of the previous station the element was opened from. */
	tabKey: string
	/** The relation followed; absent when opened from a classification entry. */
	predicateUri?: string
	direction?: RelationDirection
	/** What the breadcrumb shows for the step, e.g. "contains" or "via 3D". */
	label: string
}

/** One step of the walk through the graph. */
export interface Station {
	/** The element, or for an entry station the classification. */
	id: string
	via?: Via
	/** A classification entry: the list of all its elements, opened from the start page. */
	entry?: boolean
}

/** How a list is shown: kept per user and tab, and carried along when switching to a sibling. */
export interface ListState {
	search: string
	/** Type filter of mixed lists; empty for all types. */
	types: string[]
	filters: PropertyFilter[]
	/** `classification`, a property id, or empty for no grouping. */
	groupBy: string
	/** Property ids shown as further columns. */
	columns: string[]
	/** Group values that are collapsed. */
	collapsed: string[]
	/** With several relations to the listed classification: the one shown (its key), empty for all. */
	relation?: string
	/** The column sorted by (`name`, `classification` or a property id); absent: by name. */
	sort?: { key: string; descending: boolean }
}

export const EMPTY_LIST_STATE: ListState = { search: '', types: [], filters: [], groupBy: '', columns: [], collapsed: [] }

/** A bookmarked element or saved list, opened again from the bookmark list. */
export interface Bookmark {
	id: string
	name: string
	path: Station[]
	tabKey?: string
	list?: ListState
	/** Where the list keeps its settings, to put the saved ones back. */
	listSettingsKey?: string
}

/** The keys of the tabs of an element page. */
export const INFO_TAB = 'info'
/** A tab of the elements of one classification related to the element, along any relation. */
export const classTabKey = (classificationId: string) => `class:${classificationId}`

/** The storage is read inside the try: reading `window.localStorage` itself throws where storage is blocked. */
const read = <T,>(storage: () => Storage, key: string, fallback: T): T => {
	try {
		const raw = storage().getItem(key)
		return raw ? (JSON.parse(raw) as T) : fallback
	} catch {
		return fallback
	}
}

const write = (storage: () => Storage, key: string, value: unknown) => {
	try {
		storage().setItem(key, JSON.stringify(value))
	} catch {
		// Storage full or blocked: the setting lasts for this session only.
	}
}

const local = () => window.localStorage
const session = () => window.sessionStorage

/** The subject of the signed-in user, so settings are kept per user. */
export const useUserKey = () => {
	const auth = useAuth()
	return auth.user?.profile.sub ?? 'anonymous'
}

/**
 * A value kept per user in the browser, e.g. the start tab or the columns of a list. Settings
 * are a convenience: without storage they last for the session.
 */
export function useUserSetting<T>(name: string, fallback: T): [T, (value: T) => void] {
	const user = useUserKey()
	const key = `instance.navigation.${user}.${name}`
	const [state, setState] = useState<{ key: string; value: T }>(() => ({ key, value: read(local, key, fallback) }))

	// Another user or another setting name: read it during render instead of showing the old one.
	let value = state.value
	if (state.key !== key) {
		value = read(local, key, fallback)
		setState({ key, value })
	}

	const set = useCallback(
		(next: T) => {
			write(local, key, next)
			setState({ key, value: next })
		},
		[key],
	)

	return [value, set]
}
/** The elements of the list shown at a station. */
export interface Listed {
	stationId: string
	ids: ReadonlySet<string>
}

const NOTHING: ReadonlySet<string> = new Set()

/** Where the view stands: the walk, the tab at each depth and the element selected in the list. */
interface Place {
	path: Station[]
	tabs: Record<number, string>
	/** An element selected in the list of the last station; null when the last station itself is selected. */
	selected: string | null
}

/** The element of the last station; null on the start page or a classification list. */
export const pageOf = (path: readonly Station[]) => {
	const last = path[path.length - 1]
	return last && !last.entry ? last.id : null
}

/** The path up to a station, or a new one starting at the element. */
const adoptPath = (current: Station[], nodeId: string): Station[] => {
	const index = current.findIndex(station => !station.entry && station.id === nodeId)
	return index >= 0 ? current.slice(0, index + 1) : [{ id: nodeId }]
}

/**
 * Where an element selected outside the view (a viewer, another view, a link) is shown:
 * - the element of the page: the page;
 * - an element of the list shown: that row;
 * - an element that hangs under another in the hierarchy: the list of its classification at the
 *   element above it, with the row selected; the walk keeps the stations up to that element;
 * - any other element: opened as page.
 */
const placeOf = (current: Place, nodeId: string, listed: ReadonlySet<string>, hierarchy?: Hierarchy): Place => {
	if (nodeId === pageOf(current.path)) return { ...current, selected: null }
	if (listed.has(nodeId)) return { ...current, selected: nodeId }
	const parent = hierarchy?.parentOf(nodeId)
	const classificationId = hierarchy?.classificationOf(nodeId)
	if (parent && classificationId) {
		const path = adoptPath(current.path, parent.id)
		// A new walk does not take the tabs of the old one.
		const kept = path.length > 1 || current.path[0]?.id === parent.id ? current.tabs : {}
		return { path, tabs: { ...kept, [path.length - 1]: classTabKey(classificationId) }, selected: nodeId }
	}
	return { ...current, path: adoptPath(current.path, nodeId), selected: null }
}

const samePage = (a: readonly Station[], b: readonly Station[]) =>
	a.length === b.length && a.every((station, index) => station.id === b[index].id && !!station.entry === !!b[index].entry)

/**
 * The walk through the graph of one use case: the stations of the breadcrumb, the tab shown at each
 * depth and the element selected in the list of the last station. Kept in the session, so a reload
 * stays where it was. The selected element, or else the element of the last station, is what the
 * view shows to the host and writes to the URL; `requestedId` is that same selection as the host or
 * the URL name it, and the view follows it where it differs (see placeOf), once `ready` (the
 * hierarchy is known). Its own steps already match it, so only selections made elsewhere move it.
 * The path leads down from the top of the hierarchy the graph view groups by: where it starts at an
 * element that hangs under another (opened from the list of a classification, a link, another view
 * or the host), the elements above it are put in front, once the hierarchy is known. A classification
 * list the element was opened from stays first, to return to it.
 */
export function useNavigationPath(
	useCaseId: string | null,
	requestedId: string | null,
	isDirty: boolean,
	listed: Listed | null,
	ready: boolean,
	hierarchy?: Hierarchy,
) {
	const key = `instance.navigation.path.${useCaseId}`
	const [path, setPathState] = useState<Station[]>(() => read(session, key, []))
	const [tabs, setTabs] = useState<Record<number, string>>(() => read(session, `${key}.tabs`, {}))
	const [selected, setSelected] = useState<string | null>(() => read(session, `${key}.selected`, null))
	const [pathKey, setPathKey] = useState(key)
	const listedIds = listed && listed.stationId === path[path.length - 1]?.id ? listed.ids : NOTHING

	// Another use case: its own walk.
	let adjusted = false
	if (pathKey !== key) {
		setPathKey(key)
		setPathState(read(session, key, []))
		setTabs(read(session, `${key}.tabs`, {}))
		setSelected(read(session, `${key}.selected`, null))
		adjusted = true
	}

	// A selection made elsewhere. With unsaved changes a step off the page waits as `blockedNodeId`
	// until the user decided; selecting a row of the page does not leave it.
	const [seenRequest, setSeenRequest] = useState<string | null>(null)
	const [blockedNodeId, setBlockedNodeId] = useState<string | null>(null)
	if (!adjusted && requestedId !== seenRequest) {
		const shown = selected ?? pageOf(path)
		if (!requestedId || requestedId === shown) setSeenRequest(requestedId)
		else if (ready) {
			setSeenRequest(requestedId)
			const next = placeOf({ path, tabs, selected }, requestedId, listedIds, hierarchy)
			if (isDirty && !samePage(next.path, path)) setBlockedNodeId(requestedId)
			else {
				setPathState(next.path)
				setTabs(next.tabs)
				setSelected(next.selected)
				adjusted = true
			}
		}
	}

	// The elements above the first one of the path, checked once per first element.
	const [checkedTop, setCheckedTop] = useState<string | null>(null)
	const first = path[0]?.entry ? 1 : 0
	const top = path[first]
	if (!adjusted && hierarchy && top && top.id !== checkedTop) {
		const above = stationsAbove(hierarchy, top, new Set(path.map(station => station.id)))
		setCheckedTop(above[0]?.id ?? top.id)
		if (above.length > 1) {
			const added = above.length - 1
			setPathState([...path.slice(0, first), ...above, ...path.slice(first + 1)])
			// The tabs move with their stations; a station put in front shows the tab of the one after it.
			const shifted: Record<number, string> = {}
			Object.entries(tabs).forEach(([depth, tabKey]) => (shifted[Number(depth) < first ? Number(depth) : Number(depth) + added] = tabKey))
			above.slice(1).forEach((station, index) => {
				const classificationId = hierarchy.classificationOf(station.id)
				if (classificationId) shifted[first + index] = classTabKey(classificationId)
			})
			setTabs(shifted)
		}
	}

	useEffect(() => write(session, key, path), [key, path])
	useEffect(() => write(session, `${key}.tabs`, tabs), [key, tabs])
	useEffect(() => write(session, `${key}.selected`, selected), [key, selected])

	/** A step of the walk; the new last station is selected itself. */
	const setPath = useCallback((next: Station[], nextTabs?: Record<number, string>) => {
		setPathState(next)
		if (nextTabs) setTabs(nextTabs)
		setSelected(null)
	}, [])

	/** Another tab shows another list: the element of the page is selected again. */
	const setTab = useCallback((depth: number, tabKey: string) => {
		setTabs(current => ({ ...current, [depth]: tabKey }))
		setSelected(null)
	}, [])

	/** Selects an element of the list shown, or with null the element of the page. */
	const select = useCallback((nodeId: string | null) => setSelected(nodeId), [])

	/** Takes the step the host or the URL asked for while the page had unsaved changes. */
	const adopt = useCallback(
		(nodeId: string) => {
			setBlockedNodeId(null)
			const next = placeOf({ path, tabs, selected }, nodeId, listedIds, hierarchy)
			setPathState(next.path)
			setTabs(next.tabs)
			setSelected(next.selected)
		},
		[path, tabs, selected, listedIds, hierarchy],
	)
	const dismissBlocked = useCallback(() => setBlockedNodeId(null), [])

	return { path, tabs, selected, setPath, setTab, select, blockedNodeId, adopt, dismissBlocked }
}

/**
 * The station and the elements above it in the hierarchy, from the top down, each reached by the
 * relation that joins it to the one above; stops at an element already in `seen`.
 */
const stationsAbove = (hierarchy: Hierarchy, station: Station, seen: Set<string>): Station[] => {
	const stations: Station[] = []
	let current = station
	for (;;) {
		const parent = hierarchy.parentOf(current.id)
		if (!parent || seen.has(parent.id)) {
			stations.unshift(current)
			return stations
		}
		seen.add(parent.id)
		const classificationId = hierarchy.classificationOf(current.id) ?? ''
		stations.unshift({
			...current,
			via: { tabKey: classTabKey(classificationId), predicateUri: parent.predicateUri || undefined, direction: parent.direction, label: parent.label },
		})
		current = { id: parent.id }
	}
}
