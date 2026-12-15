// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import AddIcon from '@mui/icons-material/Add'
import ArrowDownwardIcon from '@mui/icons-material/ArrowDownward'
import ArrowUpwardIcon from '@mui/icons-material/ArrowUpward'
import ExpandMoreIcon from '@mui/icons-material/ExpandMore'
import LockIcon from '@mui/icons-material/Lock'
import SyncAltIcon from '@mui/icons-material/SyncAlt'
import { Alert, Box, Button, IconButton, Link, ListItemText, ListSubheader, Menu, MenuItem, Skeleton, Stack, Tab, Tabs, Tooltip, Typography } from '@mui/material'
import { useRef, useState, type KeyboardEvent, type ReactElement } from 'react'
import { useGetInstance } from '../../../hooks'
import { notify } from '../../progress/progressBoard'
import {
	InstanceService_Domain_Models_Navigation_RelationDirection as RelationDirection,
	NavigationService,
	type InstanceService_Api_Dto_BrowseItem as BrowseItem,
} from '../../../services/instance'
import { apiErrorMessage } from '../../../utils/apiErrorMessage'
import { InfoTab } from './InfoTab'
import { useSchemas } from './navigationApi'
import { INFO_TAB, type ListState, type Via } from './navigationState'
import { RelationList } from './RelationList'
import { useElementTabs, type ElementTab, type TabGroup, type TabRelation } from './useElementTabs'
import type { Hierarchy } from './useHierarchy'
import { useLocks, type PageDraft } from './usePageDraft'

interface ElementPageProps {
	useCaseId: string
	instanceId: string
	/** The tab chosen at this depth, kept when switching to a sibling. */
	tabKey: string | undefined
	onTab: (tabKey: string) => void
	draft: PageDraft
	pathIds: string[]
	classificationName: (id: string) => string
	/** The element selected in the list; the host's viewers show it. */
	selectedId: string | null
	onSelect: (item: BrowseItem) => void
	/** The elements of the list shown, as it reads them. */
	onListed: (ids: string[]) => void
	onOpen: (id: string, via: Via) => void
	onBack: () => void
	onSaveList: (tabKey: string, settingsKey: string, state: ListState) => void
	isAdmin: boolean
	/** The hierarchy the graph view groups by, to tell contained from linked elements. */
	hierarchy?: Hierarchy
}

/** Classification tabs shown side by side; the others are under "More". */
const VISIBLE_TABS = 6

/** The level of a tab group relative to the element: one up, one down, or beside it. */
const GROUP: Record<TabGroup, { label: string; hint: string; icon: ReactElement }> = {
	partOf: { label: 'Part of', hint: 'One level up: what the element belongs to', icon: <ArrowUpwardIcon sx={{ fontSize: 14 }} /> },
	contains: { label: 'Contains', hint: 'One level down: what belongs to the element', icon: <ArrowDownwardIcon sx={{ fontSize: 14 }} /> },
	linked: { label: 'Linked', hint: 'Related outside the hierarchy', icon: <SyncAltIcon sx={{ fontSize: 14 }} /> },
}

const tabLabel = (tab: ElementTab) =>
	tab.count !== undefined && tab.kind !== 'info' ? (
		<Stack direction="row" spacing={0.75} sx={{ alignItems: 'baseline' }}>
			<span>{tab.label}</span>
			<Box component="span" sx={{ typography: 'caption', color: 'text.secondary' }}>
				{tab.count}
			</Box>
		</Stack>
	) : (
		tab.label
	)

const tabText = (tab: ElementTab) => (tab.count !== undefined && tab.kind !== 'info' ? `${tab.label} (${tab.count})` : tab.label)

/** A relation as a sentence, e.g. "This element aggregates Space" or "BACtwin Data Point is about this element". */
const relationSentence = (relation: TabRelation, className: string) => {
	const label = relation.label.replace(/^← /, '')
	return relation.direction === RelationDirection.Incoming ? `${className} ${label} this element` : `This element ${label} ${className}`
}

const tabTitle = (tab: ElementTab) =>
	(tab.relations ?? [])
		.filter(relation => !tab.count || relation.count > 0)
		.map(relation => relationSentence(relation, tab.label))
		.join('\n')

/** A heading between the tab groups; disabled, so the tabs' own keyboard navigation passes it by. */
const groupHeading = (group: TabGroup, first: boolean) => (
	<Tab
		key={`group:${group}`}
		value={`group:${group}`}
		disabled
		icon={GROUP[group].icon}
		iconPosition="start"
		label={GROUP[group].label}
		title={GROUP[group].hint}
		sx={{
			minHeight: 40,
			minWidth: 0,
			px: 1,
			gap: 0.5,
			textTransform: 'uppercase',
			letterSpacing: 0.5,
			fontSize: 11,
			fontWeight: 600,
			color: 'text.secondary',
			'&.Mui-disabled': { color: 'text.secondary', pointerEvents: 'auto' },
			'& .MuiTab-icon': { mr: 0 },
			...(!first && { borderLeft: 1, borderColor: 'divider', ml: 1, pl: 1.5 }),
		}}
	/>
)

/**
 * One element: its title and classification, then the tab Info and one tab per classification of
 * related elements, grouped into the contained and the linked ones. The host's viewers show the
 * element, or the row selected in its list. Keyboard: arrow left and right switch tabs, arrow
 * down or Enter enter the list, Backspace goes one station back.
 */
export function ElementPage(props: Readonly<ElementPageProps>) {
	const { useCaseId, instanceId, tabKey, onTab, draft, pathIds, classificationName, selectedId, onSelect, onListed, onOpen, onBack, onSaveList, isAdmin, hierarchy } = props
	const { data: metadata, isLoading } = useGetInstance(instanceId, useCaseId)
	const classificationId = metadata?.classificationId ?? null
	const { tabs, empty, isLoading: tabsLoading } = useElementTabs(useCaseId, instanceId, classificationId, classificationName, hierarchy)
	const schemas = useSchemas(useCaseId, classificationId ? [classificationId] : [])
	const locks = useLocks(useCaseId, [instanceId])
	const lock = locks.get(instanceId)
	const lockedBy = lock && !lock.isOwn ? lock.userName ?? 'another user' : undefined
	const [focusSignal, setFocusSignal] = useState(0)
	const [moreMenu, setMoreMenu] = useState<HTMLElement | null>(null)
	const [addMenu, setAddMenu] = useState<HTMLElement | null>(null)
	const tabsRef = useRef<HTMLDivElement>(null)
	// One level up: the element this one belongs to in the hierarchy.
	const parent = hierarchy?.parentOf(instanceId)
	const { data: parentMetadata } = useGetInstance(parent?.id ?? null, useCaseId)
	const parentName = parent && parentMetadata?.id === parent.id ? parentMetadata.name || parentMetadata.classificationName : undefined

	// An element opens with Info; a tab chosen before (also an empty classification) is kept.
	const active = tabs.find(tab => tab.key === tabKey) ?? empty.find(tab => tab.key === tabKey) ?? tabs[0]
	// A chosen tab waits for the tabs to be known; showing Info meanwhile would switch under the user.
	const choosing = !!tabKey && tabsLoading

	const shown = tabs.slice(0, VISIBLE_TABS + 1)
	const more = tabs.slice(VISIBLE_TABS + 1)
	const visible = active && !shown.includes(active) ? [...shown, active] : shown

	const openFromTab = (tab: ElementTab) => (item: BrowseItem) => {
		if (!item.id) return
		// The breadcrumb names the relation the element was reached by.
		const relation =
			tab.relations?.find(candidate => (item.via ?? []).some(other => other.predicateUri === candidate.predicateUri && other.direction === candidate.direction)) ??
			tab.relations?.[0]
		onOpen(item.id, { tabKey: tab.key, predicateUri: relation?.predicateUri, direction: relation?.direction, label: relation?.label ?? tab.label })
	}

	const onKeyDown = (event: KeyboardEvent) => {
		const target = event.target as HTMLElement
		if (target.closest('input,textarea,select,[role="combobox"],[role="dialog"],[role="menu"],[aria-label="List"],[data-node-viewer]')) return
		const onTabControl = target.getAttribute('role') === 'tab'
		if (!onTabControl && event.key !== 'Backspace') return
		if (event.key === 'Backspace' && target.closest('button,a,[role="button"]') && !onTabControl) return
		const index = visible.findIndex(tab => tab.key === active?.key)
		if (event.key === 'Backspace') {
			event.preventDefault()
			onBack()
		} else if (event.key === 'ArrowRight' && index < visible.length - 1) {
			event.preventDefault()
			onTab(visible[index + 1].key)
		} else if (event.key === 'ArrowLeft') {
			event.preventDefault()
			if (index > 0) onTab(visible[index - 1].key)
			else onBack()
		} else if ((event.key === 'ArrowDown' || event.key === 'Enter') && active?.kind === 'class') {
			event.preventDefault()
			setFocusSignal(signal => signal + 1)
		}
	}

	const releaseLock = () =>
		NavigationService.releaseLocks(useCaseId, { instanceIds: [instanceId], force: true })
			.then(() => notify({ severity: 'success', title: 'Lock released' }))
			.catch(error =>
				notify({ severity: 'error', title: apiErrorMessage(error, 'The lock could not be released.') }),
			)

	if (isLoading) return <Skeleton variant="rectangular" height={120} sx={{ m: 2 }} />
	if (!metadata) return <Alert severity="error" sx={{ m: 2 }}>The element could not be read. It may have been deleted, or you may not read it.</Alert>

	return (
		<Box sx={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }} onKeyDown={onKeyDown}>
			<Box sx={{ px: 2, pt: 1.5, pb: 1 }}>
				{parent && (
					<Link
						component="button"
						underline="hover"
						color="text.secondary"
						title={`Part of ${parentName ?? ''}: one level up`}
						onClick={() => onOpen(parent.id, { tabKey: '', label: parent.label })}
						sx={{ display: 'inline-flex', alignItems: 'center', gap: 0.5, typography: 'caption', mb: 0.25 }}
					>
						<ArrowUpwardIcon sx={{ fontSize: 14 }} />
						{parentName ?? '…'}
					</Link>
				)}
				<Stack direction="row" spacing={1.5} sx={{ alignItems: 'baseline', flexWrap: 'wrap' }}>
					<Typography variant="h6" sx={{ fontWeight: 600, lineHeight: 1.3 }}>
						{metadata.name || metadata.id}
					</Typography>
					<Typography variant="body2" color="text.secondary">
						{metadata.classificationName || classificationName(classificationId ?? '')}
					</Typography>
				</Stack>
			</Box>
			{lockedBy && (
				<Alert
					severity="info"
					icon={<LockIcon fontSize="small" />}
					sx={{ mx: 2, mt: 1 }}
					action={
						isAdmin ? (
							<Button size="small" variant="outlined" onClick={releaseLock}>
								Release lock
							</Button>
						) : undefined
					}
				>
					Being edited by {lockedBy} until {new Date(lock?.expiresAt ?? '').toLocaleTimeString()}. You can look, but not change it.
				</Alert>
			)}

			<Stack direction="row" sx={{ px: 1, borderBottom: 1, borderColor: 'divider', alignItems: 'center' }}>
				<Tabs
					ref={tabsRef}
					value={choosing ? false : (active?.key ?? INFO_TAB)}
					onChange={(_event, key: string) => onTab(key)}
					variant="scrollable"
					sx={{ minHeight: 40, flexShrink: 1, minWidth: 0 }}
				>
					{visible.flatMap((tab, index) => {
						const heading = tab.group && tab.group !== visible[index - 1]?.group ? [groupHeading(tab.group, !visible.slice(0, index).some(other => other.group))] : []
						return [
							...heading,
							<Tab key={tab.key} value={tab.key} label={tabLabel(tab)} title={tabTitle(tab)} sx={{ minHeight: 40, textTransform: 'none' }} />,
						]
					})}
				</Tabs>
				{more.length > 0 && (
					<Button size="small" endIcon={<ExpandMoreIcon />} onClick={event => setMoreMenu(event.currentTarget)} sx={{ textTransform: 'none', flexShrink: 0 }}>
						More ({more.length})
					</Button>
				)}
				{empty.length > 0 && !lockedBy && (
					<Tooltip title="Link or create elements of another classification">
						<IconButton size="small" onClick={event => setAddMenu(event.currentTarget)} sx={{ flexShrink: 0 }}>
							<AddIcon fontSize="small" />
						</IconButton>
					</Tooltip>
				)}
			</Stack>

			<Menu anchorEl={moreMenu} open={!!moreMenu} onClose={() => setMoreMenu(null)}>
				{more.flatMap((tab, index) => [
					...(tab.group && tab.group !== more[index - 1]?.group
					? [
							<ListSubheader key={`group:${tab.group}`} sx={{ display: 'flex', alignItems: 'center', gap: 0.5, lineHeight: '32px' }}>
								{GROUP[tab.group].icon}
								{GROUP[tab.group].label}
							</ListSubheader>,
						]
					: []),
					<MenuItem
						key={tab.key}
						selected={tab.key === active?.key}
						onClick={() => {
							onTab(tab.key)
							setMoreMenu(null)
						}}
					>
						<ListItemText primary={tabText(tab)} secondary={tabTitle(tab)} />
					</MenuItem>,
				])}
			</Menu>
			<Menu anchorEl={addMenu} open={!!addMenu} onClose={() => setAddMenu(null)}>
				{empty.map(tab => (
					<MenuItem
						key={tab.key}
						onClick={() => {
							onTab(tab.key)
							setAddMenu(null)
						}}
					>
						<ListItemText primary={tab.label} secondary={tabTitle(tab)} />
					</MenuItem>
				))}
			</Menu>

			<Box sx={{ flex: 1, minHeight: 0 }}>
				{choosing && <Skeleton variant="rectangular" height={120} sx={{ m: 2 }} />}
				{!choosing && active?.kind === 'info' && (
					<InfoTab useCaseId={useCaseId} instanceId={instanceId} schema={classificationId ? schemas.get(classificationId) : undefined} draft={draft} lockedBy={lockedBy} />
				)}
				{!choosing && active?.kind === 'class' && (
					<RelationList
						key={active.key}
						useCaseId={useCaseId}
						source={{
							kind: 'neighbours',
							instanceId,
							relations: active.relations ?? [],
							targetClassificationIds: active.classificationId ? [active.classificationId] : [],
						}}
						settingsKey={`${classificationId}|${active.key}`}
						totalHint={active.count}
						draft={lockedBy ? undefined : draft}
						pathIds={pathIds}
						classificationName={classificationName}
						selectedId={selectedId}
						onSelect={onSelect}
						onListed={onListed}
						onOpen={openFromTab(active)}
						onSaveList={state => onSaveList(active.key, `${classificationId}|${active.key}`, state)}
						focusSignal={focusSignal}
						onLeave={() => tabsRef.current?.querySelector<HTMLElement>('[aria-selected="true"]')?.focus()}
						hierarchy={hierarchy}
					/>
				)}
			</Box>
		</Box>
	)
}
