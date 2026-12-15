// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import {
	Button,
	Checkbox,
	Dialog,
	DialogActions,
	DialogContent,
	DialogTitle,
	List,
	ListItemButton,
	ListItemIcon,
	ListItemText,
	MenuItem,
	Stack,
	TextField,
	ToggleButton,
	ToggleButtonGroup,
	Typography,
} from '@mui/material'
import { useQueries } from '@tanstack/react-query'
import { useDeferredValue, useMemo, useState } from 'react'
import {
	NavigationService,
	type InstanceService_Api_Dto_BrowseItem as BrowseItem,
	type InstanceService_Api_Dto_BrowseQuery as BrowseQuery,
} from '../../../services/instance'
import { useBrowse } from './navigationApi'
import type { TabRelation } from './useElementTabs'

interface LinkDialogProps {
	open: boolean
	onClose: () => void
	/** The chosen elements and the relation they are linked by. */
	onLink: (items: BrowseItem[], relation: TabRelation) => void
	useCaseId: string
	/** The classifications the relation allows at the other end. */
	targetClassificationIds: string[]
	/** The stations of the path before the current element, which bound the default search. */
	pathIds: string[]
	/** Elements already linked, left out of the results. */
	linkedIds: Set<string>
	classificationName: (id: string) => string
	/** The relations the elements can be linked by; with several, the user picks one. */
	relations: TabRelation[]
}

/**
 * Finds existing elements to link. By default only elements related to a station of the current
 * path are offered (e.g. the doors of the storey the room is on); the search can be widened to
 * the whole use case.
 */
export function LinkDialog({ open, onClose, onLink, useCaseId, targetClassificationIds, pathIds, linkedIds, classificationName, relations }: Readonly<LinkDialogProps>) {
	const [relationKey, setRelationKey] = useState('')
	const relation = relations.find(candidate => candidate.key === relationKey) ?? relations[0]
	const [scope, setScope] = useState<'path' | 'all'>('path')
	const [search, setSearch] = useState('')
	const deferredSearch = useDeferredValue(search)
	const [chosen, setChosen] = useState<Map<string, BrowseItem>>(new Map())

	// Path scope: per station, the relations that lead to a target classification.
	const stationCounts = useQueries({
		queries: pathIds.map(id => ({
			queryKey: ['navRelationCounts', useCaseId, id],
			queryFn: () => NavigationService.getRelationCounts(useCaseId, id),
			enabled: open && scope === 'path',
		})),
	})
	const countsStamp = stationCounts.map(result => result.dataUpdatedAt).join(',')
	const pathQueries = useMemo(
		() =>
			stationCounts.flatMap((result, index) =>
				(result.data ?? [])
					.filter(count => targetClassificationIds.includes(count.classificationId ?? ''))
					.map((count): BrowseQuery => ({
						instanceId: pathIds[index],
						relations: [{ predicateUri: count.predicateUri, direction: count.direction }],
						classificationIds: targetClassificationIds,
						search: deferredSearch,
						take: 100,
					})),
			),
		// eslint-disable-next-line react-hooks/exhaustive-deps
		[countsStamp, targetClassificationIds, pathIds, deferredSearch],
	)
	const pathResults = useQueries({
		queries: pathQueries.map(query => ({
			queryKey: ['navBrowse', useCaseId, query],
			queryFn: () => NavigationService.browse(useCaseId, query),
			enabled: open && scope === 'path',
		})),
	})

	const allQuery = useMemo(
		() => (scope === 'all' ? { classificationIds: targetClassificationIds, search: deferredSearch, take: 100 } : null),
		[scope, targetClassificationIds, deferredSearch],
	)
	const { data: all, isFetching } = useBrowse(open ? useCaseId : null, allQuery)

	const resultsStamp = pathResults.map(result => result.dataUpdatedAt).join(',')
	const candidates = useMemo(() => {
		const items = scope === 'all' ? (all?.items ?? []) : pathResults.flatMap(result => result.data?.items ?? [])
		const unique = new Map(items.filter(item => item.id && !linkedIds.has(item.id)).map(item => [item.id!, item]))
		return [...unique.values()]
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [scope, all, resultsStamp, linkedIds])

	const toggle = (item: BrowseItem) =>
		setChosen(current => {
			const next = new Map(current)
			if (next.has(item.id!)) next.delete(item.id!)
			else next.set(item.id!, item)
			return next
		})

	const cancel = () => {
		setChosen(new Map())
		onClose()
	}

	const confirm = () => {
		if (!relation) return
		onLink([...chosen.values()], relation)
		setChosen(new Map())
		onClose()
	}

	return (
		<Dialog open={open} onClose={cancel} maxWidth="sm" fullWidth>
			<DialogTitle>Link existing elements</DialogTitle>
			<DialogContent>
				<Stack spacing={1.5} sx={{ pt: 1 }}>
					<Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
						<TextField size="small" fullWidth autoFocus label="Search" value={search} onChange={event => setSearch(event.target.value)} />
						<ToggleButtonGroup size="small" exclusive value={scope} onChange={(_event, value) => value && setScope(value)}>
							<ToggleButton value="path">Current path</ToggleButton>
							<ToggleButton value="all">Whole use case</ToggleButton>
						</ToggleButtonGroup>
					</Stack>
					{relations.length > 1 && (
						<TextField select size="small" label="Relation" value={relation?.key ?? ''} onChange={event => setRelationKey(event.target.value)}>
							{relations.map(candidate => (
								<MenuItem key={candidate.key} value={candidate.key}>
									{candidate.label}
								</MenuItem>
							))}
						</TextField>
					)}
					{candidates.length === 0 && !isFetching && (
						<Typography variant="body2" color="text.secondary">
							{scope === 'path' ? 'Nothing found along the current path. Widen the search to the whole use case.' : 'Nothing found.'}
						</Typography>
					)}
					<List dense sx={{ maxHeight: 360, overflowY: 'auto' }}>
						{candidates.map(item => (
							<ListItemButton key={item.id} onClick={() => toggle(item)}>
								<ListItemIcon>
									<Checkbox edge="start" size="small" checked={chosen.has(item.id!)} tabIndex={-1} disableRipple />
								</ListItemIcon>
								<ListItemText primary={item.name || item.id} secondary={classificationName(item.classificationId ?? '')} />
							</ListItemButton>
						))}
					</List>
				</Stack>
			</DialogContent>
			<DialogActions>
				<Button variant="outlined" onClick={cancel}>Cancel</Button>
				<Button variant="contained" disabled={chosen.size === 0 || !relation} onClick={confirm}>
					Link {chosen.size || ''}
				</Button>
			</DialogActions>
		</Dialog>
	)
}
