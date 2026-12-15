// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import ArrowDropDownIcon from '@mui/icons-material/ArrowDropDown'
import ChevronRightIcon from '@mui/icons-material/ChevronRight'
import HomeIcon from '@mui/icons-material/HomeOutlined'
import { Box, Button, CircularProgress, IconButton, ListItemText, Menu, MenuItem, Stack, TextField, Tooltip, Typography } from '@mui/material'
import { useDeferredValue, useState } from 'react'
import { useGetInstance } from '../../../hooks'
import {
	InstanceService_Domain_Models_Navigation_RelationDirection as RelationDirection,
	type InstanceService_Api_Dto_BrowseQuery as BrowseQuery,
} from '../../../services/instance'
import { useBrowse, useRelationCounts } from './navigationApi'
import type { Station } from './navigationState'

interface BreadcrumbProps {
	useCaseId: string
	path: Station[]
	classificationName: (id: string) => string
	onHome: () => void
	onJump: (index: number) => void
	/** Switches station `index` to a sibling, keeping depth, tab and filters where possible. */
	onSibling: (index: number, siblingId: string) => void
}

/** Longer paths show the first station and the last ones; the stations between are behind "…". */
const MAX_SHOWN = 5
const SHOWN_AT_END = 3

/**
 * The walk through the graph, on one line. Each station shows its name and returns to it when
 * clicked; type and relation are in its tooltip. Its arrow lists the siblings along the same
 * relation, e.g. the other storeys of the building. The middle of a long walk is collapsed into
 * "…", which lists the stations hidden there.
 */
export function Breadcrumb({ useCaseId, path, classificationName, onHome, onJump, onSibling }: Readonly<BreadcrumbProps>) {
	const [hiddenMenu, setHiddenMenu] = useState<HTMLElement | null>(null)
	const collapsed = path.length > MAX_SHOWN
	const hidden = collapsed ? path.slice(1, path.length - SHOWN_AT_END).map((station, offset) => ({ station, index: offset + 1 })) : []
	const shown = path.map((station, index) => ({ station, index })).filter(({ index }) => !hidden.some(entry => entry.index === index))

	return (
		<Stack direction="row" sx={{ alignItems: 'center', flexWrap: 'nowrap', overflow: 'hidden', px: 2, py: 0.5, gap: 0.25 }} aria-label="Path">
			<Tooltip title="Start">
				<IconButton size="small" onClick={onHome} aria-label="start">
					<HomeIcon fontSize="small" />
				</IconButton>
			</Tooltip>
			{shown.map(({ station, index }) => (
				<Stack key={`${index}-${station.id}`} direction="row" sx={{ alignItems: 'center', minWidth: 0, flexShrink: index === path.length - 1 ? 0 : 1 }}>
					{collapsed && index === path.length - SHOWN_AT_END && (
						<>
							<ChevronRightIcon fontSize="small" color="disabled" />
							<Tooltip title={`${hidden.length} more`}>
								<Button size="small" color="inherit" aria-label="hidden stations" onClick={event => setHiddenMenu(event.currentTarget)} sx={{ minWidth: 0, px: 1 }}>
									…
								</Button>
							</Tooltip>
						</>
					)}
					<ChevronRightIcon fontSize="small" color="disabled" />
					<StationButton
						useCaseId={useCaseId}
						station={station}
						parent={path[index - 1]}
						current={index === path.length - 1}
						classificationName={classificationName}
						onClick={() => onJump(index)}
						onSibling={siblingId => onSibling(index, siblingId)}
					/>
				</Stack>
			))}
			<Menu anchorEl={hiddenMenu} open={!!hiddenMenu} onClose={() => setHiddenMenu(null)}>
				{hidden.map(({ station, index }) => (
					<HiddenStation
						key={`${index}-${station.id}`}
						useCaseId={useCaseId}
						station={station}
						classificationName={classificationName}
						onClick={() => {
							setHiddenMenu(null)
							onJump(index)
						}}
					/>
				))}
			</Menu>
		</Stack>
	)
}

/** Name and type of a station: of the element, or for an entry station of the classification. */
function useStationLabel(useCaseId: string, station: Station, classificationName: (id: string) => string) {
	const { data: metadata } = useGetInstance(station.entry ? null : station.id, useCaseId)
	const type = station.entry ? 'Classification' : metadata?.classificationName || classificationName(metadata?.classificationId ?? '')
	const name = station.entry ? classificationName(station.id) : (metadata?.name ?? '…')
	return { type, name }
}

/** The relation a station was reached by, e.g. "aggregates", or "is about (towards the previous element)". */
const relationText = (station: Station) => {
	const label = station.via?.label?.replace(/^← /, '')
	if (!label) return ''
	return station.via?.direction === RelationDirection.Incoming ? `${label} (towards the previous element)` : label
}

function HiddenStation({ useCaseId, station, classificationName, onClick }: { useCaseId: string; station: Station; classificationName: (id: string) => string; onClick: () => void }) {
	const { type, name } = useStationLabel(useCaseId, station, classificationName)
	return (
		<MenuItem onClick={onClick}>
			<ListItemText primary={name} secondary={[type, relationText(station)].filter(Boolean).join(' · ')} />
		</MenuItem>
	)
}

function StationButton({
	useCaseId,
	station,
	parent,
	current,
	classificationName,
	onClick,
	onSibling,
}: {
	useCaseId: string
	station: Station
	parent?: Station
	current: boolean
	classificationName: (id: string) => string
	onClick: () => void
	onSibling: (id: string) => void
}) {
	const { type, name } = useStationLabel(useCaseId, station, classificationName)
	const [menu, setMenu] = useState<HTMLElement | null>(null)
	const [search, setSearch] = useState('')
	const deferredSearch = useDeferredValue(search)

	// Siblings: the elements the previous station lists along the same relation. Asked for with the
	// classifications at the other end of that relation: without them the server weighs the rights
	// of every classification of the use case, over a thousand for IFC.
	const followsRelation = !!menu && !!parent && !parent.entry && !!station.via?.predicateUri
	const { data: parentCounts, isFetching: isLoadingCounts } = useRelationCounts(useCaseId, followsRelation ? parent!.id : null)
	const siblingClassifications = parentCounts
		?.filter(count => count.predicateUri === station.via?.predicateUri && count.direction === station.via?.direction && count.classificationId)
		.map(count => count.classificationId!)
	const siblingQuery: BrowseQuery | null =
		menu && parent && station.via
			? parent.entry
				? { classificationIds: [parent.id], search: deferredSearch || undefined, take: 50 }
				: station.via.predicateUri && siblingClassifications
					? {
							instanceId: parent.id,
							relations: [{ predicateUri: station.via.predicateUri, direction: station.via.direction }],
							classificationIds: siblingClassifications,
							search: deferredSearch || undefined,
							take: 50,
						}
					: null
			: null
	const { data: siblings, isFetching: isFetchingSiblings } = useBrowse(useCaseId, siblingQuery)
	const isLoadingSiblings = isFetchingSiblings || (!parentCounts && isLoadingCounts)

	const relation = relationText(station)
	return (
		<Box sx={{ display: 'flex', alignItems: 'center', minWidth: 0 }}>
			<Tooltip
				title={
					<>
						<div>{type}</div>
						{relation && <div>Relation: {relation}</div>}
					</>
				}
			>
				<Button size="small" color={current ? 'primary' : 'inherit'} onClick={onClick} sx={{ textTransform: 'none', minWidth: 0, py: 0.25 }}>
					<Typography variant="body2" noWrap sx={{ fontWeight: current ? 600 : 400, maxWidth: current ? 320 : 200 }}>
						{name}
					</Typography>
				</Button>
			</Tooltip>
			{parent && station.via && (
				<IconButton size="small" aria-label="siblings" onClick={event => setMenu(event.currentTarget)} sx={{ p: 0.25 }}>
					<ArrowDropDownIcon fontSize="small" />
				</IconButton>
			)}
			<Menu anchorEl={menu} open={!!menu} onClose={() => setMenu(null)} slotProps={{ paper: { sx: { maxHeight: 420, minWidth: 260 } } }}>
				<Box sx={{ px: 1.5, pb: 1 }} onKeyDown={event => event.stopPropagation()}>
					<TextField size="small" fullWidth autoFocus placeholder="Search" value={search} onChange={event => setSearch(event.target.value)} />
					<Stack direction="row" sx={{ alignItems: 'center', gap: 0.75, minHeight: 20 }}>
						<Typography variant="caption" color="text.secondary">
							{siblings ? `${siblings.total ?? 0} along this relation` : 'Loading…'}
						</Typography>
						{isLoadingSiblings && <CircularProgress size={12} aria-label="loading" />}
					</Stack>
				</Box>
				{!siblings && isLoadingSiblings && (
					<Box sx={{ display: 'flex', justifyContent: 'center', py: 2 }}>
						<CircularProgress size={24} />
					</Box>
				)}
				{(siblings?.items ?? []).map(sibling => (
					<MenuItem
						key={sibling.id}
						selected={sibling.id === station.id}
						onClick={() => {
							setMenu(null)
							if (sibling.id && sibling.id !== station.id) onSibling(sibling.id)
						}}
					>
						<ListItemText primary={sibling.name || sibling.id} secondary={classificationName(sibling.classificationId ?? '')} />
					</MenuItem>
				))}
			</Menu>
		</Box>
	)
}
