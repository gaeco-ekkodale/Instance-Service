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
import ChevronRightIcon from '@mui/icons-material/ChevronRight'
import BookmarkAddIcon from '@mui/icons-material/BookmarkAddOutlined'
import CloseIcon from '@mui/icons-material/Close'
import DeleteIcon from '@mui/icons-material/DeleteOutlined'
import EditIcon from '@mui/icons-material/EditOutlined'
import ErrorIcon from '@mui/icons-material/ErrorOutlined'
import ExpandLessIcon from '@mui/icons-material/ExpandLess'
import ExpandMoreIcon from '@mui/icons-material/ExpandMore'
import FileDownloadIcon from '@mui/icons-material/FileDownloadOutlined'
import FilterListIcon from '@mui/icons-material/FilterList'
import LinkIcon from '@mui/icons-material/Link'
import LinkOffIcon from '@mui/icons-material/LinkOff'
import LockIcon from '@mui/icons-material/Lock'
import RestoreIcon from '@mui/icons-material/Restore'
import SearchIcon from '@mui/icons-material/Search'
import ViewAgendaIcon from '@mui/icons-material/ViewAgendaOutlined'
import ViewColumnIcon from '@mui/icons-material/ViewColumnOutlined'
import {
	alpha,
	Badge,
	Box,
	Button,
	Checkbox,
	Chip,
	Divider,
	IconButton,
	InputAdornment,
	LinearProgress,
	ListItemText,
	ListSubheader,
	Menu,
	MenuItem,
	Stack,
	Table,
	TableBody,
	TableCell,
	TableHead,
	TableRow,
	TableSortLabel,
	TextField,
	ToggleButton,
	Tooltip,
	Typography,
} from '@mui/material'
import { Fragment, useDeferredValue, useEffect, useMemo, useRef, useState, type KeyboardEvent } from 'react'
import {
	InstanceService_Domain_Models_Navigation_RelationDirection as RelationDirection,
	NavigationService,
	type InstanceService_Api_Dto_BrowseItem as BrowseItem,
	type InstanceService_Api_Dto_BrowseQuery as BrowseQuery,
	type InstanceService_Api_Dto_SchemaProperty as SchemaProperty,
} from '../../../services/instance'
import { GraphModal } from '../../../components/GraphModal'
import { notify } from '../../progress/progressBoard'
import { downloadCsv, toCsv } from '../table/csvExport'
import { CreateNode } from '../../instanceEditor/CreateNode'
import { pendingSx } from '../../instances/pendingSx'
import { DeleteDialog } from './DeleteDialog'
import { FilterDialog } from './FilterDialog'
import { describeFilter } from './propertyFormat'
import { LinkDialog } from './LinkDialog'
import { linkNow } from './linkNow'
import { LinkToDialog } from './LinkToDialog'
import { useBrowse, useSchemas } from './navigationApi'
import { EMPTY_LIST_STATE, useUserSetting, type ListState } from './navigationState'
import { displayValue, validate } from './propertyFormat'
import { PropertyInput } from './PropertyValue'
import { SetValueDialog } from './SetValueDialog'
import type { TabRelation } from './useElementTabs'
import type { Hierarchy } from './useHierarchy'
import { NAME_FIELD, relationKey, useLocks, type PageDraft, type RelationRef } from './usePageDraft'

/** What a list shows: the neighbours of an element along some relations, or whole classifications. */
export type ListSource =
	| { kind: 'neighbours'; instanceId: string; relations: TabRelation[]; targetClassificationIds: string[] }
	| { kind: 'classifications'; classificationIds: string[] }

const PAGE = 100
const TYPE_KEY = 'classification'
const NAME_KEY = 'name'
/** Rows read per request for the CSV export, and the most it reads. */
const EXPORT_PAGE = 1000
const EXPORT_MAX = 50_000

/** Header cells: small, quiet, on the paper colour, so the values carry the list. */
const headSx = { typography: 'caption', fontWeight: 600, color: 'text.secondary', bgcolor: 'background.paper', whiteSpace: 'nowrap', py: 0.75 } as const

interface RelationListProps {
	useCaseId: string
	source: ListSource
	/** Where the list's settings are kept: per tab, so siblings share them. */
	settingsKey: string
	/** The number of elements without search and filters, for "x of y". */
	totalHint?: number
	/** The page draft; without it the list is read-only (start page). */
	draft?: PageDraft
	/** The stations before the page's element, for linking within the path. */
	pathIds?: string[]
	classificationName: (id: string) => string
	/** The selected row; the host's viewers show it. */
	selectedId: string | null
	onSelect: (item: BrowseItem) => void
	/** The elements the list read, to tell where an element selected elsewhere is shown. */
	onListed?: (ids: string[]) => void
	onOpen: (item: BrowseItem) => void
	onSaveList?: (state: ListState) => void
	/** Keyboard focus moves into the list when this counter changes. */
	focusSignal?: number
	/** Arrow up on the first row, arrow left or Escape: back to the tabs. */
	onLeave?: () => void
	/** The hierarchy the graph view groups by, for how many elements hang under each row. */
	hierarchy?: Hierarchy
}

/**
 * A list of elements. The toolbar searches, filters by type and by any readable property, groups by
 * type or by a value list and adds columns; grouping, columns and filters are kept per user and tab.
 * One click on a row selects its element, which the viewers of the host then show, and the list
 * stays; arrow up and down move the selection. A double click, Enter, arrow right or the row's
 * "Open" opens the element. With a page draft the list is also where values are edited, elements
 * created, linked, unlinked and deleted. The list of a whole classification adds elements with the
 * instance editor.
 */
export function RelationList(props: Readonly<RelationListProps>) {
	const { useCaseId, source, settingsKey, totalHint, draft, pathIds = [], classificationName, selectedId, onSelect, onListed, onOpen, onSaveList, focusSignal, onLeave, hierarchy } = props

	const [state, setState] = useUserSetting<ListState>(`list.${settingsKey}`, EMPTY_LIST_STATE)
	const update = (change: Partial<ListState>) => setState({ ...state, ...change })
	const [search, setSearch] = useState(state.search)
	const deferredSearch = useDeferredValue(search)
	const [take, setTake] = useState(PAGE)
	const [editing, setEditing] = useState(false)
	const [selected, setSelected] = useState<Set<string>>(new Set())
	const [anchor, setAnchor] = useState<string | null>(null)
	const [dialog, setDialog] = useState<'filter' | 'link' | 'linkTo' | 'set' | 'delete' | 'add' | null>(null)
	const [groupMenu, setGroupMenu] = useState<HTMLElement | null>(null)
	const [exporting, setExporting] = useState(false)
	const [addTitle, setAddTitle] = useState('Create Instance')
	const [columnsMenu, setColumnsMenu] = useState<HTMLElement | null>(null)
	const [createMenu, setCreateMenu] = useState<HTMLElement | null>(null)
	const listRef = useRef<HTMLDivElement>(null)

	const targetIds = source.kind === 'neighbours' ? source.targetClassificationIds : source.classificationIds
	const schemas = useSchemas(useCaseId, targetIds)

	// Several relations lead to the listed elements: all of them, or the one chosen.
	const relations = useMemo(() => (source.kind === 'neighbours' ? source.relations : []), [source])
	// Relation column and filter only when the elements are reached along more than one of them.
	const multiRelation = relations.filter(relation => relation.count > 0).length > 1
	const shownRelations = useMemo(
		() => (state.relation && relations.some(relation => relation.key === state.relation) ? relations.filter(relation => relation.key === state.relation) : relations),
		[relations, state.relation],
	)

	// Settings of another tab: start from its own search.
	const [shownKey, setShownKey] = useState(settingsKey)
	if (shownKey !== settingsKey) {
		setShownKey(settingsKey)
		setSearch(state.search)
		setTake(PAGE)
		setSelected(new Set())
	}

	useEffect(() => {
		if (deferredSearch !== state.search) setState({ ...state, search: deferredSearch })
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [deferredSearch])

	// Only a new request moves the focus; a list mounted later does not take it.
	const [mountedFocus] = useState(focusSignal)

	const baseQuery = useMemo<BrowseQuery>(
		() => ({
			...(source.kind === 'neighbours'
				? { instanceId: source.instanceId, relations: shownRelations.map(({ predicateUri, direction }) => ({ predicateUri, direction })) }
				: {}),
			classificationIds: state.types.length ? state.types : targetIds,
			search: deferredSearch || undefined,
			filters: state.filters,
		}),
		[source, shownRelations, targetIds, state.types, state.filters, deferredSearch],
	)

	const query = useMemo<BrowseQuery>(
		() => ({
			...baseQuery,
			sort: [
				...(state.groupBy ? [{ key: state.groupBy }] : []),
				...(state.sort && state.sort.key !== state.groupBy ? [state.sort] : []),
				...(state.sort?.key === NAME_KEY ? [] : [{ key: NAME_KEY }]),
			],
			take,
			countValuesOf: state.groupBy ? [state.groupBy] : [],
		}),
		[baseQuery, state.groupBy, state.sort, take],
	)
	const { data, isFetching } = useBrowse(useCaseId, query)
	const items = useMemo(() => data?.items ?? [], [data])
	useEffect(() => {
		onListed?.(items.map(item => item.id ?? ''))
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [items])
	// eslint-disable-next-line react-hooks/exhaustive-deps
	useEffect(() => () => onListed?.([]), [])
	const locks = useLocks(useCaseId, items.map(item => item.id ?? ''))

	// Columns: the required properties of the listed classifications and those the user added.
	const allProperties = useMemo(() => {
		const byId = new Map<string, SchemaProperty>()
		schemas.forEach(schema => (schema.properties ?? []).forEach(property => property.id && !byId.has(property.id) && byId.set(property.id, property)))
		return [...byId.values()]
	}, [schemas])
	const columns = useMemo(() => {
		const required = allProperties.filter(property => property.isRequired).slice(0, 4).map(property => property.id!)
		const ids = [...new Set([...required, ...state.columns])]
		return ids.map(id => allProperties.find(property => property.id === id)).filter((property): property is SchemaProperty => !!property)
	}, [allProperties, state.columns])
	const groupable = allProperties.filter(property => property.enumValues?.length)
	const mixed = targetIds.length > 1

	const propertyOf = (item: { classificationId?: string | null }, id: string) =>
		schemas.get(item.classificationId ?? '')?.properties?.find(property => property.id === id)

	// A relation between the page's element and another one, as the draft keeps it.
	const relationRef = (relation: TabRelation, otherId: string): RelationRef | undefined =>
		source.kind !== 'neighbours'
			? undefined
			: relation.direction === RelationDirection.Outgoing
				? { subjectId: source.instanceId, predicateUri: relation.predicateUri, objectId: otherId }
				: { subjectId: otherId, predicateUri: relation.predicateUri, objectId: source.instanceId }

	const reaches = (item: BrowseItem, relation: TabRelation) =>
		(item.via ?? []).some(other => other.predicateUri === relation.predicateUri && other.direction === relation.direction)

	// The relations of a row to the page's element among those shown, for unlinking.
	const relationsOf = (item: BrowseItem): RelationRef[] => {
		const via = shownRelations.filter(relation => reaches(item, relation))
		return (via.length ? via : shownRelations.length === 1 ? shownRelations : [])
			.map(relation => relationRef(relation, item.id!))
			.filter((relation): relation is RelationRef => !!relation)
	}
	const viaLabel = (item: BrowseItem) =>
		relations
			.filter(relation => reaches(item, relation))
			.map(relation => relation.label)
			.join(', ')
	const relationLabel = (predicateUri: string, direction: RelationDirection) =>
		relations.find(relation => relation.predicateUri === predicateUri && relation.direction === direction)?.label ?? ''

	// Links in the draft show as new rows until they are saved.
	const draftLinks = draft && source.kind === 'neighbours'
		? draft.links.filter(link => shownRelations.some(relation => link.predicateUri === relation.predicateUri &&
			(relation.direction === RelationDirection.Outgoing ? link.subjectId === source.instanceId : link.objectId === source.instanceId)))
		: []
	const draftCreates = draft && source.kind === 'neighbours'
		? draft.creates.filter(create => shownRelations.some(relation => create.predicateUri === relation.predicateUri && create.direction === relation.direction))
		: []
	// The columns besides name and properties: type for mixed lists, relation for several relations.
	const extraColumns = (mixed ? 1 : 0) + (multiRelation ? 1 : 0)

	// Rows in list order, grouped when a grouping is chosen.
	const groupOf = (item: BrowseItem) =>
		!state.groupBy ? '' : state.groupBy === TYPE_KEY ? (item.classificationId ?? '') : (item.properties?.[state.groupBy] ?? '')
	const groupLabel = (value: string) => {
		if (state.groupBy === TYPE_KEY) return classificationName(value)
		const property = allProperties.find(candidate => candidate.id === state.groupBy)
		return displayValue(property, value) || 'not recorded'
	}
	const groupCounts = new Map((data?.valueCounts?.[state.groupBy] ?? []).map(count => [count.value ?? '', count.count ?? 0]))
	const visible = items.filter(item => !state.collapsed.includes(groupOf(item)))
	const current = items.find(item => item.id === selectedId) ?? null

	const select = (id: string, range: boolean) => {
		setSelected(current => {
			const next = new Set(current)
			if (range && anchor) {
				const ids = visible.map(item => item.id!)
				const [from, to] = [ids.indexOf(anchor), ids.indexOf(id)].sort((a, b) => a - b)
				ids.slice(from, to + 1).forEach(rowId => next.add(rowId))
			} else if (next.has(id)) next.delete(id)
			else next.add(id)
			return next
		})
		setAnchor(id)
	}
	const selectedItems = items.filter(item => selected.has(item.id!))

	const onKeyDown = (event: KeyboardEvent) => {
		const target = event.target as HTMLElement
		if (target.closest('input,textarea,[role="combobox"],[role="dialog"],[role="menu"]')) return
		if (event.key === 'Enter' && target.closest('button,a,[role="button"]')) return
		const index = current ? visible.indexOf(current) : -1
		if (event.key === 'ArrowDown') {
			event.preventDefault()
			const next = visible[Math.min(index + 1, visible.length - 1)]
			if (next && next !== current) onSelect(next)
		} else if (event.key === 'ArrowUp') {
			event.preventDefault()
			if (index <= 0) onLeave?.()
			else onSelect(visible[index - 1])
		} else if (event.key === 'ArrowLeft' || event.key === 'Escape') {
			event.preventDefault()
			onLeave?.()
		} else if ((event.key === 'Enter' || event.key === 'ArrowRight') && current) {
			event.preventDefault()
			onOpen(current)
		}
	}

	// Entering the list by keyboard selects the first entry, unless one is selected.
	useEffect(() => {
		if (!focusSignal || focusSignal === mountedFocus) return
		listRef.current?.focus()
		if (!current && visible[0]) onSelect(visible[0])
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [focusSignal, mountedFocus])

	// The selected row stays in sight, also when it was selected elsewhere.
	useEffect(() => {
		if (selectedId) listRef.current?.querySelector(`[data-row-id="${CSS.escape(selectedId)}"]`)?.scrollIntoView({ block: 'nearest' })
	}, [selectedId, items])

	const creatable = [...schemas.values()].filter(schema => schema.canCreate)
	// The list of one classification adds standalone elements of it, where the user may create them.
	const addable = source.kind === 'classifications' && source.classificationIds.length === 1 && creatable.length > 0 ? source.classificationIds[0] : null
	const canDelete = selectedItems.length > 0 && selectedItems.every(item => schemas.get(item.classificationId ?? '')?.canDelete)
	const filteredTotal = data?.total ?? 0
	const unfiltered = totalHint ?? filteredTotal
	const isFiltered = !!deferredSearch || state.filters.length > 0 || state.types.length > 0

	// A header click sorts by its column, a second one descending, a third one back to the name.
	const sortBy = (key: string) => {
		const sort = state.sort
		if (sort?.key !== key) update({ sort: { key, descending: false } })
		else if (!sort.descending) update({ sort: { key, descending: true } })
		else update({ sort: undefined })
	}
	const sortedBy = (key: string) => (state.sort ? state.sort.key === key : key === NAME_KEY)
	const sortHeader = (key: string, label: string) => (
		<TableSortLabel active={sortedBy(key)} direction={state.sort?.key === key && state.sort.descending ? 'desc' : 'asc'} onClick={() => sortBy(key)}>
			{label}
		</TableSortLabel>
	)

	/** Every row of the list as filtered and sorted, in its columns, as a CSV file. */
	const exportCsv = async () => {
		setExporting(true)
		try {
			const rows: BrowseItem[] = []
			for (let skip = 0; skip < EXPORT_MAX; skip += EXPORT_PAGE) {
				const page = await NavigationService.browse(useCaseId, { ...query, countValuesOf: [], skip, take: EXPORT_PAGE })
				rows.push(...(page.items ?? []))
				if ((page.items?.length ?? 0) < EXPORT_PAGE || rows.length >= (page.total ?? 0)) break
			}
			const header = ['Name', ...(mixed ? ['Type'] : []), ...(multiRelation ? ['Relation'] : []), ...columns.map(property => property.name ?? property.id ?? '')]
			const body = rows.map(item => [
				item.name ?? '',
				...(mixed ? [classificationName(item.classificationId ?? '')] : []),
				...(multiRelation ? [viaLabel(item)] : []),
				...columns.map(property => {
					const own = propertyOf(item, property.id!)
					return own ? displayValue(own, item.properties?.[property.id!] ?? '') : ''
				}),
			])
			downloadCsv(toCsv(header, body), `${settingsKey.split('|').pop()?.split(/[/#]/).pop() || 'list'}.csv`)
		} catch {
			notify({ severity: 'error', title: 'The list could not be exported.' })
		} finally {
			setExporting(false)
		}
	}

	const cell = (item: BrowseItem, property: SchemaProperty) => {
		const own = propertyOf(item, property.id!)
		if (!own) return <Typography variant="body2" color="text.disabled">—</Typography>
		const stored = item.properties?.[property.id!] ?? ''
		const drafted = draft?.getValue(item.id!, property.id!)
		const value = drafted ?? stored
		const locked = locks.get(item.id!)
		if (editing && draft && !(locked && !locked.isOwn)) {
			return <PropertyInput property={own} value={value} onChange={next => draft.setValue(item.id!, own.id!, next, stored, item.version)} />
		}
		return (
			<Typography variant="body2" sx={drafted !== undefined ? pendingSx : undefined} color={value ? 'text.primary' : 'text.disabled'}>
				{displayValue(own, value) || (own.isRequired ? 'open' : '—')}
			</Typography>
		)
	}

	return (
		<Box sx={{ display: 'flex', height: '100%', minHeight: 0 }}>
			<Box sx={{ flex: 1, minWidth: 0, display: 'flex', flexDirection: 'column' }}>
				{/* Toolbar: search and the list's settings on the left, what changes elements on the right. */}
				<Stack direction="row" spacing={0.5} sx={{ px: 1.5, py: 1, alignItems: 'center', flexWrap: 'wrap', rowGap: 1 }}>
					<TextField
						size="small"
						placeholder="Search"
						value={search}
						onChange={event => setSearch(event.target.value)}
						sx={{ width: 240, mr: 0.5 }}
						slotProps={{ input: { startAdornment: <InputAdornment position="start"><SearchIcon fontSize="small" /></InputAdornment> } }}
					/>
					{mixed && (
						<TextField
							select
							size="small"
							label="Type"
							value={state.types}
							onChange={event => update({ types: event.target.value as unknown as string[] })}
							slotProps={{ select: { multiple: true, renderValue: value => ((value as string[]).length ? (value as string[]).map(classificationName).join(', ') : 'All') } }}
							sx={{ minWidth: 140 }}
						>
							{targetIds.map(id => (
								<MenuItem key={id} value={id}>
									<Checkbox size="small" checked={state.types.includes(id)} />
									<ListItemText primary={classificationName(id)} />
								</MenuItem>
							))}
						</TextField>
					)}
					{multiRelation && (
						<TextField select size="small" label="Relation" value={shownRelations.length === 1 && state.relation ? state.relation : ''} onChange={event => update({ relation: event.target.value })} sx={{ minWidth: 140 }}>
							<MenuItem value="">All</MenuItem>
							{relations.filter(relation => relation.count > 0).map(relation => (
								<MenuItem key={relation.key} value={relation.key}>
									{relation.label}
								</MenuItem>
							))}
						</TextField>
					)}
					<Tooltip title="Filter by a value">
						<IconButton size="small" onClick={() => setDialog('filter')} aria-label="filter">
							<Badge color="primary" badgeContent={state.filters.length} invisible={!state.filters.length}>
								<FilterListIcon fontSize="small" />
							</Badge>
						</IconButton>
					</Tooltip>
					<Tooltip title={state.groupBy ? `Grouped by ${state.groupBy === TYPE_KEY ? 'type' : (allProperties.find(property => property.id === state.groupBy)?.name ?? '')}` : 'Group'}>
						<IconButton size="small" onClick={event => setGroupMenu(event.currentTarget)} color={state.groupBy ? 'primary' : 'default'} aria-label="group">
							<ViewAgendaIcon fontSize="small" />
						</IconButton>
					</Tooltip>
					<Tooltip title="Columns">
						<IconButton size="small" onClick={event => setColumnsMenu(event.currentTarget)} aria-label="columns">
							<ViewColumnIcon fontSize="small" />
						</IconButton>
					</Tooltip>
					<Tooltip title="Download as CSV">
						<span>
							<IconButton size="small" onClick={() => void exportCsv()} disabled={exporting || filteredTotal === 0} aria-label="download as CSV">
								<FileDownloadIcon fontSize="small" />
							</IconButton>
						</span>
					</Tooltip>
					{onSaveList && (
						<Tooltip title="Save this list to the bookmarks">
							<IconButton size="small" onClick={() => onSaveList({ ...state, search })} aria-label="save list">
								<BookmarkAddIcon fontSize="small" />
							</IconButton>
						</Tooltip>
					)}
					<Box sx={{ flex: 1 }} />
					{addable && (
						<Button size="small" variant="contained" disableElevation startIcon={<AddIcon />} onClick={() => setDialog('add')}>
							Add
						</Button>
					)}
					{draft && source.kind === 'neighbours' && creatable.length > 0 && (
						<Button size="small" startIcon={<AddIcon />} onClick={event => setCreateMenu(event.currentTarget)}>
							Create
						</Button>
					)}
					{draft && source.kind === 'neighbours' && (
						<Button size="small" startIcon={<LinkIcon />} onClick={() => setDialog('link')}>
							Link
						</Button>
					)}
					{draft && (
						<ToggleButton size="small" value="edit" selected={editing} onChange={() => setEditing(!editing)} sx={{ py: 0.25, px: 1, textTransform: 'none' }}>
							<EditIcon fontSize="small" sx={{ mr: 0.5 }} /> Edit
						</ToggleButton>
					)}
				</Stack>

				{/* What applies to the checked rows. */}
				{selectedItems.length > 0 && (
					<Stack
						direction="row"
						spacing={0.5}
						sx={theme => ({ mx: 1.5, mb: 1, px: 1, py: 0.25, alignItems: 'center', borderRadius: 1, bgcolor: alpha(theme.palette.primary.main, 0.08) })}
					>
						<Typography variant="body2" sx={{ fontWeight: 600, mr: 1 }}>
							{selectedItems.length} selected
						</Typography>
						<Button size="small" startIcon={<LinkIcon />} onClick={() => setDialog('linkTo')}>
							Link to …
						</Button>
						{draft && source.kind === 'neighbours' && (
							<Button size="small" startIcon={<LinkOffIcon />} onClick={() => selectedItems.forEach(item => relationsOf(item).forEach(draft.unlink))}>
								Unlink
							</Button>
						)}
						{draft && editing && selectedItems.length > 1 && (
							<Button size="small" onClick={() => setDialog('set')}>
								Set value
							</Button>
						)}
						{canDelete && (
							<Button size="small" color="error" startIcon={<DeleteIcon />} onClick={() => setDialog('delete')}>
								Delete
							</Button>
						)}
						<Box sx={{ flex: 1 }} />
						<Tooltip title="Clear the selection">
							<IconButton size="small" onClick={() => setSelected(new Set())} aria-label="clear the selection">
								<CloseIcon fontSize="small" />
							</IconButton>
						</Tooltip>
					</Stack>
				)}

				{/* Active filters, with how many of the list they leave. */}
				{isFiltered && (
					<Stack direction="row" spacing={0.5} sx={{ px: 1.5, pb: 1, flexWrap: 'wrap', alignItems: 'center', rowGap: 0.5 }}>
						<Typography variant="caption" color="text.secondary" sx={{ mr: 1 }}>
							{filteredTotal} of {unfiltered}
						</Typography>
						{state.filters.map((filter, index) => (
							<Chip
								key={`${filter.propertyId}-${index}`}
								size="small"
								variant="outlined"
								label={describeFilter(filter, allProperties.find(property => property.id === filter.propertyId))}
								onDelete={() => update({ filters: state.filters.filter((_, other) => other !== index) })}
							/>
						))}
						{state.types.length > 0 && <Chip size="small" variant="outlined" label={`Type: ${state.types.map(classificationName).join(', ')}`} onDelete={() => update({ types: [] })} />}
					</Stack>
				)}

				{isFetching || exporting ? <LinearProgress sx={{ height: 2 }} /> : <Divider />}

				<Box ref={listRef} tabIndex={0} onKeyDown={onKeyDown} sx={{ flex: 1, overflow: 'auto', outline: 'none' }} aria-label="List">
					<Table
						size="small"
						stickyHeader
						sx={{
							'& td': { borderBottomColor: 'divider' },
							'& th': headSx,
							'& tbody tr.MuiTableRow-hover:hover': { bgcolor: 'action.hover' },
						}}
					>
						<TableHead>
							<TableRow>
								<TableCell padding="checkbox">
									<Checkbox
										size="small"
										checked={visible.length > 0 && visible.every(item => selected.has(item.id!))}
										indeterminate={selected.size > 0 && !visible.every(item => selected.has(item.id!))}
										onChange={event => setSelected(event.target.checked ? new Set(visible.map(item => item.id!)) : new Set())}
									/>
								</TableCell>
								<TableCell>{sortHeader(NAME_KEY, 'Name')}</TableCell>
								{mixed && <TableCell>{sortHeader(TYPE_KEY, 'Type')}</TableCell>}
								{multiRelation && <TableCell>Relation</TableCell>}
								{columns.map(property => (
									<TableCell key={property.id}>{sortHeader(property.id!, `${property.name}${property.isRequired ? ' *' : ''}`)}</TableCell>
								))}
								<TableCell align="right">{hierarchy ? 'Below' : ''}</TableCell>
							</TableRow>
						</TableHead>
						<TableBody>
							{/* New elements of the draft, with the relation to the page's element preset. */}
							{draftCreates.map(create => {
								const schema = schemas.get(create.classificationId)
								const error = draft?.errors[create.tempId]
								return (
									<TableRow key={create.tempId} sx={{ backgroundColor: 'action.hover' }}>
										<TableCell padding="checkbox">
											<Chip size="small" color="success" label="new" />
										</TableCell>
										<TableCell>
											<TextField size="small" placeholder="Name" autoFocus value={create.values[NAME_FIELD] ?? ''} onChange={event => draft!.setCreateValue(create.tempId, NAME_FIELD, event.target.value)} />
										</TableCell>
										{mixed && <TableCell>{schema?.name}</TableCell>}
										{multiRelation && <TableCell>{relationLabel(create.predicateUri, create.direction)}</TableCell>}
										{columns.map(property => {
											const own = schema?.properties?.find(candidate => candidate.id === property.id)
											const value = create.values[property.id!] ?? ''
											return (
												<TableCell key={property.id} sx={own?.isRequired && !value ? { outline: '1px dashed', outlineColor: 'warning.main' } : undefined}>
													{own ? <PropertyInput property={own} value={value} onChange={next => draft!.setCreateValue(create.tempId, property.id!, next)} /> : '—'}
												</TableCell>
											)
										})}
										<TableCell align="right">
											{error && (
												<Tooltip title={error}>
													<ErrorIcon color="error" fontSize="small" />
												</Tooltip>
											)}
											<IconButton size="small" onClick={() => draft!.removeCreate(create.tempId)} aria-label="remove new element">
												<DeleteIcon fontSize="small" />
											</IconButton>
										</TableCell>
									</TableRow>
								)
							})}

							{/* Links of the draft. */}
							{draftLinks.map(relation => {
								const otherId = relation.subjectId === (source as { instanceId: string }).instanceId ? relation.objectId : relation.subjectId
								const error = draft?.errors[relationKey(relation)]
								return (
									<TableRow key={relationKey(relation)} sx={{ backgroundColor: 'action.hover' }}>
										<TableCell padding="checkbox">
											<Chip size="small" color="success" label="linked" />
										</TableCell>
										<TableCell colSpan={columns.length + extraColumns + 1}>{relation.label ?? otherId}</TableCell>
										<TableCell align="right">
											{error && (
												<Tooltip title={error}>
													<ErrorIcon color="error" fontSize="small" />
												</Tooltip>
											)}
											<IconButton size="small" onClick={() => draft!.restore(relation)} aria-label="undo link">
												<RestoreIcon fontSize="small" />
											</IconButton>
										</TableCell>
									</TableRow>
								)
							})}

							{items.map((item, index) => {
								const group = groupOf(item)
								const startsGroup = state.groupBy && (index === 0 || groupOf(items[index - 1]) !== group)
								const collapsed = state.collapsed.includes(group)
								const groupItems = startsGroup ? items.filter(other => groupOf(other) === group) : []
								const rowRelations = relationsOf(item)
								const unlinked = rowRelations.length > 0 && rowRelations.some(relation => draft?.isUnlinked(relation))
								const lock = locks.get(item.id!)
								const below = hierarchy?.childCountOf(item.id!) ?? 0
								const error = draft?.errors[item.id!] ?? rowRelations.map(relation => draft?.errors[relationKey(relation)]).find(Boolean)
								const invalid = editing && draft && columns.some(property => {
									const own = propertyOf(item, property.id!)
									const value = draft.getValue(item.id!, property.id!)
									return own && value !== undefined && !!validate(own, value)
								})

								return (
									<Fragment key={item.id}>
										{startsGroup && (
											<TableRow>
												<TableCell padding="checkbox">
													<Checkbox
														size="small"
														checked={groupItems.every(other => selected.has(other.id!))}
														onChange={event =>
															setSelected(current => {
																const next = new Set(current)
																groupItems.forEach(other => (event.target.checked ? next.add(other.id!) : next.delete(other.id!)))
																return next
															})
														}
													/>
												</TableCell>
												<TableCell colSpan={columns.length + extraColumns + 2} sx={{ fontWeight: 600, cursor: 'pointer', bgcolor: 'action.hover' }}
													onClick={() => update({ collapsed: collapsed ? state.collapsed.filter(value => value !== group) : [...state.collapsed, group] })}>
													{collapsed ? <ExpandMoreIcon fontSize="small" sx={{ verticalAlign: 'middle' }} /> : <ExpandLessIcon fontSize="small" sx={{ verticalAlign: 'middle' }} />}{' '}
													{groupLabel(group)} ({groupCounts.get(group) ?? groupItems.length})
												</TableCell>
											</TableRow>
										)}
										{!collapsed && (
											<TableRow
												hover
												data-row-id={item.id}
												selected={item.id === selectedId}
												onClick={() => onSelect(item)}
												onDoubleClick={event => !(event.target as HTMLElement).closest('input,textarea,button,[role="combobox"]') && onOpen(item)}
												sx={{
													cursor: 'pointer',
													'& .row-open': { color: 'text.disabled' },
													'&:hover .row-open, &.Mui-selected .row-open': { color: 'primary.main' },
													...(unlinked ? { textDecoration: 'line-through', opacity: 0.6 } : {}),
												}}
											>
												<TableCell padding="checkbox" onClick={event => event.stopPropagation()}>
													<Checkbox size="small" checked={selected.has(item.id!)} onClick={event => select(item.id!, event.shiftKey)} />
												</TableCell>
												<TableCell>
													<Stack direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
														{editing && draft ? (
															<TextField
																size="small"
																value={draft.getValue(item.id!, NAME_FIELD) ?? item.name ?? ''}
																onChange={event => draft.setValue(item.id!, NAME_FIELD, event.target.value, item.name ?? '', item.version)}
																onClick={event => event.stopPropagation()}
															/>
														) : (
															<Typography variant="body2" sx={{ fontWeight: 500, ...(draft?.getValue(item.id!, NAME_FIELD) !== undefined ? pendingSx : {}) }}>
																{draft?.getValue(item.id!, NAME_FIELD) ?? (item.name || item.id)}
															</Typography>
														)}
													</Stack>
												</TableCell>
												{mixed && <TableCell>{classificationName(item.classificationId ?? '')}</TableCell>}
												{multiRelation && <TableCell>{viaLabel(item)}</TableCell>}
												{columns.map(property => (
													<TableCell key={property.id} onClick={event => editing && event.stopPropagation()}>
														{cell(item, property)}
													</TableCell>
												))}
												<TableCell align="right" sx={{ whiteSpace: 'nowrap' }}>
													{lock && !lock.isOwn && (
														<Tooltip title={`Being edited by ${lock.userName} until ${new Date(lock.expiresAt ?? '').toLocaleTimeString()}`}>
															<LockIcon fontSize="small" color="warning" />
														</Tooltip>
													)}
													{(error || invalid) && (
														<Tooltip title={error ?? 'A value does not fit its data type'}>
															<ErrorIcon fontSize="small" color="error" />
														</Tooltip>
													)}
													{unlinked && (
														<Tooltip title="Undo unlink">
															<IconButton size="small" onClick={event => { event.stopPropagation(); rowRelations.forEach(draft!.restore) }}>
																<RestoreIcon fontSize="small" />
															</IconButton>
														</Tooltip>
													)}
													<Tooltip title={below ? `Open: ${below} ${below === 1 ? 'element' : 'elements'} one level down` : 'Open'}>
														<Button
															className="row-open"
															size="small"
															aria-label="open"
															startIcon={below ? <ArrowDownwardIcon sx={{ fontSize: '14px !important' }} /> : undefined}
															endIcon={<ChevronRightIcon fontSize="small" />}
															onClick={event => {
																event.stopPropagation()
																onOpen(item)
															}}
															sx={{ py: 0, px: 0.5, minWidth: 0, color: 'inherit', fontVariantNumeric: 'tabular-nums', '& .MuiButton-startIcon': { mr: 0.25 }, '& .MuiButton-endIcon': { ml: 0.25 } }}
														>
															{below || ''}
														</Button>
													</Tooltip>
												</TableCell>
											</TableRow>
										)}
									</Fragment>
								)
							})}
						</TableBody>
					</Table>
					{items.length === 0 && draftCreates.length === 0 && !isFetching && (
						<Stack direction="row" spacing={2} sx={{ p: 2, alignItems: 'center' }}>
							<Typography variant="body2" color="text.secondary">
								No entries.
							</Typography>
							{addable && !isFiltered && (
								<Button size="small" startIcon={<AddIcon />} onClick={() => setDialog('add')}>
									Add the first one
								</Button>
							)}
						</Stack>
					)}
					{filteredTotal > items.length && (
						<Box sx={{ p: 1, textAlign: 'center' }}>
							<Button size="small" onClick={() => setTake(take + PAGE)}>
								Show more ({items.length} of {filteredTotal})
							</Button>
						</Box>
					)}
				</Box>
			</Box>

			<Menu anchorEl={groupMenu} open={!!groupMenu} onClose={() => setGroupMenu(null)}>
				<ListSubheader sx={{ lineHeight: '32px' }}>Group by</ListSubheader>
				{[
					{ id: '', name: 'Nothing' },
					...(mixed ? [{ id: TYPE_KEY, name: 'Type' }] : []),
					...groupable.map(property => ({ id: property.id!, name: property.name ?? property.id! })),
				].map(option => (
					<MenuItem
						key={option.id}
						dense
						selected={state.groupBy === option.id}
						onClick={() => {
							update({ groupBy: option.id, collapsed: [] })
							setGroupMenu(null)
						}}
					>
						{option.name}
					</MenuItem>
				))}
			</Menu>

			<Menu anchorEl={columnsMenu} open={!!columnsMenu} onClose={() => setColumnsMenu(null)}>
				{allProperties.map(property => (
					<MenuItem
						key={property.id}
						dense
						disabled={property.isRequired}
						onClick={() =>
							update({ columns: state.columns.includes(property.id!) ? state.columns.filter(id => id !== property.id) : [...state.columns, property.id!] })
						}
					>
						<Checkbox size="small" checked={property.isRequired || state.columns.includes(property.id!)} />
						<ListItemText primary={property.name} secondary={property.propertySetName} />
					</MenuItem>
				))}
			</Menu>

			<Menu anchorEl={createMenu} open={!!createMenu} onClose={() => setCreateMenu(null)}>
				{creatable.flatMap(schema =>
					shownRelations.map(relation => (
						<MenuItem
							key={`${schema.classificationId}|${relation.key}`}
							onClick={() => {
								draft!.addCreate({ classificationId: schema.classificationId!, predicateUri: relation.predicateUri, direction: relation.direction })
								setEditing(true)
								setCreateMenu(null)
							}}
						>
							<ListItemText primary={schema.name} secondary={shownRelations.length > 1 ? relation.label : undefined} />
						</MenuItem>
					)),
				)}
			</Menu>

			<FilterDialog
				open={dialog === 'filter'}
				onClose={() => setDialog(null)}
				onAdd={filter => update({ filters: [...state.filters, filter] })}
				properties={allProperties}
				baseQuery={baseQuery}
				useCaseId={useCaseId}
			/>
			{draft && source.kind === 'neighbours' && (
				<LinkDialog
					open={dialog === 'link'}
					onClose={() => setDialog(null)}
					useCaseId={useCaseId}
					targetClassificationIds={source.targetClassificationIds}
					pathIds={pathIds}
					linkedIds={new Set(items.map(item => item.id!))}
					classificationName={classificationName}
					relations={shownRelations}
					onLink={(chosen, relation) =>
						chosen.forEach(item => {
							const link = relationRef(relation, item.id!)
							if (link) draft.link({ ...link, label: item.name ?? undefined })
						})
					}
				/>
			)}
			{dialog === 'linkTo' && (
				<LinkToDialog
					open
					onClose={() => setDialog(null)}
					useCaseId={useCaseId}
					items={selectedItems}
					classificationName={classificationName}
					onLink={links => {
						if (draft) {
							links.forEach(draft.link)
							notify({ severity: 'info', title: `${links.length} ${links.length === 1 ? 'link' : 'links'} added to the changes – save to write them` })
						} else void linkNow(useCaseId, links)
						setSelected(new Set())
					}}
				/>
			)}
			{draft && dialog === 'set' && (
				<SetValueDialog open onClose={() => setDialog(null)} items={selectedItems} schemas={schemas} locks={locks} draft={draft} />
			)}
			{dialog === 'add' && addable && (
				<GraphModal modalTitle={addTitle} className="w-full max-w-3xl" open onClose={() => setDialog(null)}>
					<CreateNode setModalTitle={setAddTitle} targetNodeId={null} setTargetNodeId={() => setDialog(null)} classificationId={addable} />
				</GraphModal>
			)}
			{dialog === 'delete' && (
				<DeleteDialog
					open
					onClose={() => setDialog(null)}
					useCaseId={useCaseId}
					items={selectedItems}
					onDeleted={ids => {
						setSelected(current => new Set([...current].filter(id => !ids.includes(id))))
						draft?.forget(ids)
					}}
				/>
			)}
		</Box>
	)
}
