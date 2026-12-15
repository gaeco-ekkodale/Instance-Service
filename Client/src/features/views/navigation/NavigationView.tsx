// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import ArrowBackIcon from '@mui/icons-material/ArrowBack'
import { Box, Button, Dialog, DialogActions, DialogContent, DialogContentText, DialogTitle, Divider, IconButton, Stack, Tooltip } from '@mui/material'
import { jwtDecode } from 'jwt-decode'
import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useAuth } from 'react-oidc-context'
import { notify } from '../../progress/progressBoard'
import { useGetInstance } from '../../../hooks'
import type { JwtDTO } from '../../../models/JwtDTO'
import type { InstanceService_Api_Dto_BrowseItem as BrowseItem } from '../../../services/instance'
import { useHost } from '../../host/hostContext'
import { useInstances } from '../../instances/instancesContext'
import { randomId, setLeaveGuard } from '../../instances/leaveGuard'
import { BookmarksMenu } from './BookmarksMenu'
import { Breadcrumb } from './Breadcrumb'
import { DraftBar } from './DraftBar'
import { ElementPage } from './ElementPage'
import { useClassificationCounts } from './navigationApi'
import { pageOf, useNavigationPath, useUserSetting, type Bookmark, type ListState, type Via } from './navigationState'
import { RelationList } from './RelationList'
import { StartPage } from './StartPage'
import { useHierarchy } from './useHierarchy'
import { usePageDraft } from './usePageDraft'

/** The client role that may release the locks of others; the service checks it as well. */
const ADMIN_ROLE = 'admin'

/** The service's client, named by the label `app.client: core-instance` (KEYCLOAK_CLIENT_ID of the server). */
const SERVICE_CLIENT = 'core-instance'

/** Whether the access token carries the admin role of the service's client, as the service checks it. */
const hasAdminRole = (token: string | undefined) => {
	if (!token) return false
	try {
		return jwtDecode<JwtDTO>(token).resource_access?.[SERVICE_CLIENT]?.roles?.includes(ADMIN_ROLE) ?? false
	} catch {
		return false
	}
}

/**
 * The navigation view: one element at a time, its related elements as tabs per classification,
 * their list, and the path to the element as breadcrumb, from the top of the hierarchy the graph
 * view groups by. One click on a row selects the element: the host's viewers show it, the list
 * stays. A double click, Enter or "Open" opens it; the back button goes up one station. Changes of a
 * page form one draft; leaving the page with unsaved changes asks first.
 * The selection is one: the selected row, or else the element of the page. The view writes it to the
 * URL and reports it to the host; a selection made elsewhere (a viewer, another view, a link) is
 * placed in the view by the rule of useNavigationPath.
 */
export function NavigationView() {
	const { useCaseId, nodeId, navigateToNode, hostRequest, reportSelection, graph, graphIsLoading } = useInstances()
	const auth = useAuth()
	const isAdmin = hasAdminRole(auth.user?.access_token)
	const hierarchy = useHierarchy(graph)
	// Without instances there is no hierarchy to wait for.
	const hierarchyReady = !!hierarchy || (!graphIsLoading && !graph?.instances?.length)

	// The elements of the list shown, by the station it belongs to, to select a row picked elsewhere.
	const [listed, setListed] = useState<{ stationId: string; ids: ReadonlySet<string> } | null>(null)

	// The host's selection when the view opens on nothing else, e.g. after a reload with the selection
	// in the host's URL: the view opens on it, once.
	const host = useHost()
	const [openedOn, setOpenedOn] = useState(() => {
		const selection = host.selection
		return selection?.nodeId && (!selection.useCaseId || selection.useCaseId === useCaseId) ? selection.nodeId : null
	})

	const [dirty, setDirty] = useState(false)
	// The selection as the host (a viewer picked an element) or else the URL names it.
	const { path, tabs, selected, setPath, setTab, select, blockedNodeId, adopt, dismissBlocked } = useNavigationPath(
		useCaseId,
		hostRequest ?? nodeId ?? openedOn,
		dirty,
		listed,
		hierarchyReady,
		hierarchy,
	)
	const current = path[path.length - 1]
	const pageId = pageOf(path)
	/** The selection: the selected row, or else the element of the page. */
	const shownId = selected ?? pageId
	if (openedOn && (shownId === openedOn || nodeId || hostRequest)) setOpenedOn(null)
	const draft = usePageDraft(useCaseId, pageId)
	// Read by the path on the next render; kept as state so the path can decide during render.
	if (dirty !== draft.count > 0) setDirty(draft.count > 0)
	const [bookmarks, setBookmarks] = useUserSetting<Bookmark[]>(`bookmarks.${useCaseId}`, [])
	// Opening a saved list remounts the lists, so they read the restored settings.
	const [listVersion, setListVersion] = useState(0)

	// Names of the classifications, from the start page's counts.
	const { data: counts } = useClassificationCounts(useCaseId)
	const names = useMemo(() => new Map((counts ?? []).map(count => [count.classificationId ?? '', count.name ?? ''])), [counts])
	const classificationName = useCallback((id: string) => names.get(id) || id.split(/[/#]/).filter(Boolean).pop() || id, [names])

	// The URL names the selection, so graph and table open the same one; the host learns it, and its
	// viewers show it. A new page is a new history entry; selecting rows on a page replaces it.
	const { data: page } = useGetInstance(pageId, useCaseId)
	const pageClassification = page?.id === pageId ? (page?.classificationId ?? null) : null
	const knownClassification = selected ? hierarchy?.classificationOf(selected) : undefined
	const { data: row } = useGetInstance(selected && !knownClassification ? selected : null, useCaseId)
	const shownClassification = selected ? (knownClassification ?? (row?.id === selected ? row?.classificationId : null) ?? null) : pageClassification
	const writtenPage = useRef<string | null | undefined>(undefined)
	useEffect(() => {
		if ((shownId ?? null) !== (nodeId ?? null)) navigateToNode(shownId ?? undefined, { replace: writtenPage.current === pageId })
		writtenPage.current = pageId
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [shownId])
	// A row the user selected opens the viewer bar, also when it was closed or the row is selected again.
	const reveal = useRef(false)
	const [revealed, setRevealed] = useState(0)
	useEffect(() => {
		if (!shownId || !shownClassification) return
		const options = reveal.current ? { showViewers: true } : undefined
		reveal.current = false
		reportSelection(shownId, shownClassification, options)
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [shownId, shownClassification, revealed])
	const selectRow = (item: BrowseItem) => {
		if (!item.id) return
		reveal.current = true
		setRevealed(count => count + 1)
		select(item.id)
	}
	const onListed = (stationId: string) => (ids: string[]) => setListed({ stationId, ids: new Set(ids) })

	// Leaving the page with unsaved changes asks to save, discard or stay.
	const [pending, setPending] = useState<(() => void) | null>(null)
	const guard = useCallback((change: () => void) => (draft.count > 0 ? setPending(() => change) : change()), [draft.count])

	// The header (view switch, use case) asks the same before the page is left.
	const guardRef = useRef(guard)
	useEffect(() => {
		guardRef.current = guard
	}, [guard])
	useEffect(() => setLeaveGuard(proceed => guardRef.current(proceed)), [])

	// The URL moved elsewhere (browser back, a viewer) while the page had changes: back to this page, then ask.
	const [restoring, setRestoring] = useState(false)
	if (blockedNodeId) {
		const target = blockedNodeId
		dismissBlocked()
		setPending(() => () => adopt(target))
		setRestoring(true)
	}
	if (restoring && (nodeId ?? null) === (shownId ?? null)) setRestoring(false)
	useEffect(() => {
		if (restoring) navigateToNode(shownId ?? undefined)
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [restoring])

	useEffect(() => {
		if (draft.count === 0) return
		const warn = (event: BeforeUnloadEvent) => event.preventDefault()
		window.addEventListener('beforeunload', warn)
		return () => window.removeEventListener('beforeunload', warn)
	}, [draft.count])

	const resolvePending = async (save: boolean) => {
		const change = pending
		setPending(null)
		if (save) {
			// What failed stays in the draft and on the page; the user decides again.
			if ((await draft.save()) > 0) return
		} else draft.discard()
		change?.()
	}

	const open = (id: string, via?: Via) =>
		guard(() => {
			// A station of the path: back to it instead of walking in a circle.
			const index = path.findIndex(station => !station.entry && station.id === id)
			if (index >= 0) setPath(path.slice(0, index + 1))
			// Below the element shown (or the hierarchy not known yet), or from a classification list: one
			// step further. Elsewhere in the hierarchy: the path to it, put in front by useNavigationPath.
			else if (!hierarchy || current?.entry || hierarchy.parentOf(id)?.id === pageId) setPath([...path, { id, via }])
			else setPath([{ id }])
		})

	const jump = (index: number) => guard(() => setPath(path.slice(0, index + 1)))
	const back = () => path.length && guard(() => setPath(path.slice(0, -1)))
	const home = () => guard(() => setPath([]))

	// A sibling takes the place of its station; the stations after it are dropped, the tabs kept.
	const sibling = (index: number, siblingId: string) =>
		guard(() => setPath([...path.slice(0, index), { ...path[index], id: siblingId }]))

	const openBookmark = (bookmark: Bookmark) =>
		guard(() => {
			const depth = bookmark.path.length - 1
			setPath(bookmark.path, bookmark.tabKey ? { ...tabs, [depth]: bookmark.tabKey } : tabs)
			if (bookmark.list && bookmark.tabKey) {
				// The list reads its settings when it is shown; the saved ones are put in place first.
				const settingsKey = bookmark.listSettingsKey
				if (settingsKey) {
					try {
						window.localStorage.setItem(settingsKey, JSON.stringify(bookmark.list))
					} catch {
						// Without storage the list opens with its current settings.
					}
				}
				setListVersion(value => value + 1)
			}
		})

	const addBookmark = (entry: Omit<Bookmark, 'id'>) => {
		setBookmarks([...bookmarks, { ...entry, id: randomId() }])
		notify({ severity: 'success', title: 'Added to the bookmarks' })
	}

	const userKey = auth.user?.profile.sub ?? 'anonymous'
	const saveList = (tabKey: string, settingsKey: string, state: ListState) => {
		const name = window.prompt('Name of the saved list', state.filters.length ? `${state.filters.length} filters` : 'Saved list')
		if (!name) return
		addBookmark({ name, path, tabKey, list: state, listSettingsKey: `instance.navigation.${userKey}.list.${settingsKey}` })
	}

	if (!useCaseId) return null

	const openItem = (item: BrowseItem, via?: Via) => item.id && open(item.id, via)

	return (
		<Box sx={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0, bgcolor: 'background.paper' }}>
			<Stack direction="row" spacing={0.5} sx={{ alignItems: 'center', pl: 1, pr: 1.5, minHeight: 44 }}>
				<Tooltip title="Back one station (Backspace)">
					<span>
						<IconButton size="small" onClick={back} disabled={!path.length} aria-label="back one station">
							<ArrowBackIcon fontSize="small" />
						</IconButton>
					</span>
				</Tooltip>
				<Box sx={{ flex: 1, minWidth: 0 }}>
					<Breadcrumb useCaseId={useCaseId} path={path} classificationName={classificationName} onHome={home} onJump={jump} onSibling={sibling} />
				</Box>
				<BookmarksMenu
					bookmarks={bookmarks}
					onOpen={openBookmark}
					onAddCurrent={pageId ? () => addBookmark({ name: page?.name || `Element ${pageId.slice(0, 8)}`, path }) : undefined}
					onRename={(id, name) => setBookmarks(bookmarks.map(bookmark => (bookmark.id === id ? { ...bookmark, name } : bookmark)))}
					onRemove={id => setBookmarks(bookmarks.filter(bookmark => bookmark.id !== id))}
				/>
			</Stack>
			<Divider />

			<Box sx={{ flex: 1, minHeight: 0 }}>
				{!current && (
					<StartPage
						useCaseId={useCaseId}
						onOpenClassification={id => guard(() => setPath([{ id, entry: true }]))}
						bookmarks={bookmarks}
						onOpenBookmark={openBookmark}
					/>
				)}
				{current?.entry && (
					<RelationList
						key={listVersion}
						useCaseId={useCaseId}
						source={{ kind: 'classifications', classificationIds: [current.id] }}
						settingsKey={`entry|${current.id}`}
						totalHint={counts?.find(count => count.classificationId === current.id)?.count}
						classificationName={classificationName}
						selectedId={selected}
						onSelect={selectRow}
						onListed={onListed(current.id)}
						onOpen={item => openItem(item, { tabKey: 'entry', label: '' })}
						onSaveList={state => saveList('entry', `entry|${current.id}`, state)}
						hierarchy={hierarchy}
					/>
				)}
				{pageId && (
					<ElementPage
						key={`${pageId}-${listVersion}`}
						useCaseId={useCaseId}
						instanceId={pageId}
						tabKey={tabs[path.length - 1]}
						onTab={tabKey => setTab(path.length - 1, tabKey)}
						draft={draft}
						pathIds={path.slice(0, -1).filter(station => !station.entry).map(station => station.id)}
						classificationName={classificationName}
						selectedId={selected}
						onSelect={selectRow}
						onListed={onListed(pageId)}
						onOpen={open}
						onBack={back}
						onSaveList={saveList}
						isAdmin={isAdmin}
						hierarchy={hierarchy}
					/>
				)}
			</Box>

			<DraftBar draft={draft} />

			<Dialog open={!!pending} onClose={() => setPending(null)}>
				<DialogTitle>Unsaved changes</DialogTitle>
				<DialogContent>
					<DialogContentText>This page has {draft.count} unsaved changes. Save them before leaving?</DialogContentText>
				</DialogContent>
				<DialogActions>
					<Button variant="outlined" onClick={() => setPending(null)}>
						Cancel
					</Button>
					<Button variant="outlined" color="error" onClick={() => void resolvePending(false)}>
						Discard
					</Button>
					<Button variant="contained" onClick={() => void resolvePending(true)}>
						Save
					</Button>
				</DialogActions>
			</Dialog>
		</Box>
	)
}
