// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import SearchIcon from '@mui/icons-material/Search'
import {
	Alert,
	Button,
	Dialog,
	DialogActions,
	DialogContent,
	DialogTitle,
	InputAdornment,
	LinearProgress,
	List,
	ListItemButton,
	ListItemText,
	MenuItem,
	Stack,
	TextField,
	Typography,
} from '@mui/material'
import { useDeferredValue, useMemo, useState } from 'react'
import { useGetRelations } from '../../../hooks'
import type { InstanceService_Api_Dto_BrowseItem as BrowseItem } from '../../../services/instance'
import { useBrowse, useClassificationCounts } from './navigationApi'
import type { RelationRef } from './usePageDraft'
import { takesAnyClass } from '../../../utils/ontologyClasses'

/** A relation the ontology allows between the selected elements and a target classification. */
interface LinkOption {
	key: string
	targetClassificationId: string
	predicateUri: string
	/** Whether the selected elements are the subject of the relation. */
	itemsAreSubject: boolean
	label: string
}

interface LinkToDialogProps {
	open: boolean
	onClose: () => void
	useCaseId: string
	/** The selected elements, all of one classification. */
	items: BrowseItem[]
	classificationName: (id: string) => string
	onLink: (relations: RelationRef[]) => void
}

const lastSegment = (uri: string) => uri.split(/[/#]/).filter(Boolean).pop() ?? uri

/**
 * Links every selected element with one element: search the target among the classifications the
 * ontology relates the selected ones to, then pick the relation when there are several.
 */
export function LinkToDialog({ open, onClose, useCaseId, items, classificationName, onLink }: Readonly<LinkToDialogProps>) {
	const sourceIds = [...new Set(items.map(item => item.classificationId ?? ''))]
	const source = sourceIds.length === 1 ? sourceIds[0] : null
	const { data: ontologyRelations, isLoading: relationsLoading } = useGetRelations(open && source ? encodeURIComponent(source) : undefined)
	const { data: readableCounts } = useClassificationCounts(useCaseId)

	const options = useMemo(() => {
		if (!source) return [] as LinkOption[]
		const readable = new Set((readableCounts ?? []).map(count => count.classificationId ?? ''))
		const result = new Map<string, LinkOption>()
		// An end of owl:Thing takes every readable classification.
		const targets = (end: string | null | undefined) => (takesAnyClass(end) ? [...readable] : end && readable.has(end) ? [end] : [])
		for (const relation of ontologyRelations ?? []) {
			const predicateUri = relation.predicateId
			if (!predicateUri) continue
			const label = relation.label || lastSegment(predicateUri)
			if (relation.subjectId === source)
				for (const target of targets(relation.objectId))
					result.set(`out|${predicateUri}|${target}`, { key: `out|${predicateUri}|${target}`, targetClassificationId: target, predicateUri, itemsAreSubject: true, label })
			if (relation.objectId === source)
				for (const target of targets(relation.subjectId))
					result.set(`in|${predicateUri}|${target}`, { key: `in|${predicateUri}|${target}`, targetClassificationId: target, predicateUri, itemsAreSubject: false, label: `← ${label}` })
		}
		return [...result.values()]
	}, [source, ontologyRelations, readableCounts])
	const targetClassificationIds = useMemo(() => [...new Set(options.map(option => option.targetClassificationId))], [options])

	const [search, setSearch] = useState('')
	const deferredSearch = useDeferredValue(search)
	const query = useMemo(
		() => (targetClassificationIds.length ? { classificationIds: targetClassificationIds, search: deferredSearch || undefined, sort: [{ key: 'name' }], take: 50 } : null),
		[targetClassificationIds, deferredSearch],
	)
	const { data, isFetching } = useBrowse(open ? useCaseId : null, query)
	const selectedIds = new Set(items.map(item => item.id))
	const candidates = (data?.items ?? []).filter(item => item.id && !selectedIds.has(item.id))

	const [target, setTarget] = useState<BrowseItem | null>(null)
	const targetOptions = options.filter(option => option.targetClassificationId === target?.classificationId)
	const [optionKey, setOptionKey] = useState('')
	const option = targetOptions.find(candidate => candidate.key === optionKey) ?? targetOptions[0]

	const close = () => {
		setTarget(null)
		setOptionKey('')
		setSearch('')
		onClose()
	}

	const confirm = () => {
		if (!target?.id || !option) return
		onLink(
			items.map(item =>
				option.itemsAreSubject
					? { subjectId: item.id!, predicateUri: option.predicateUri, objectId: target.id!, label: target.name ?? undefined }
					: { subjectId: target.id!, predicateUri: option.predicateUri, objectId: item.id!, label: target.name ?? undefined },
			),
		)
		close()
	}

	return (
		<Dialog open={open} onClose={close} maxWidth="sm" fullWidth>
			<DialogTitle>
				Link {items.length} {items.length === 1 ? 'element' : 'elements'} to …
			</DialogTitle>
			<DialogContent>
				{!source ? (
					<Alert severity="info">Select elements of one classification to link them together.</Alert>
				) : !relationsLoading && options.length === 0 ? (
					<Alert severity="info">The ontology relates {classificationName(source)} to nothing you may read.</Alert>
				) : (
					<Stack spacing={1.5} sx={{ pt: 1 }}>
						<TextField
							size="small"
							fullWidth
							autoFocus
							placeholder={`Search ${targetClassificationIds.map(classificationName).join(', ')}`}
							value={search}
							onChange={event => setSearch(event.target.value)}
							slotProps={{ input: { startAdornment: <InputAdornment position="start"><SearchIcon fontSize="small" /></InputAdornment> } }}
						/>
						{isFetching ? <LinearProgress sx={{ height: 2 }} /> : <div style={{ height: 2 }} />}
						<List dense sx={{ height: 300, overflowY: 'auto', border: 1, borderColor: 'divider', borderRadius: 1, py: 0 }}>
							{candidates.map(item => (
								<ListItemButton key={item.id} selected={item.id === target?.id} onClick={() => setTarget(item)}>
									<ListItemText primary={item.name || item.id} secondary={classificationName(item.classificationId ?? '')} />
								</ListItemButton>
							))}
							{candidates.length === 0 && !isFetching && (
								<Typography variant="body2" color="text.secondary" sx={{ p: 2 }}>
									Nothing found.
								</Typography>
							)}
						</List>
						{targetOptions.length > 1 && (
							<TextField select size="small" label="Relation" value={option?.key ?? ''} onChange={event => setOptionKey(event.target.value)}>
								{targetOptions.map(candidate => (
									<MenuItem key={candidate.key} value={candidate.key}>
										{candidate.label}
									</MenuItem>
								))}
							</TextField>
						)}
						{target && option && (
							<Typography variant="body2" color="text.secondary">
								{option.itemsAreSubject
									? `Each of the ${items.length} ${option.label} ${target.name || target.id}.`
									: `${target.name || target.id} ${option.label.replace(/^← /, '')} each of the ${items.length}.`}
							</Typography>
						)}
					</Stack>
				)}
			</DialogContent>
			<DialogActions>
				<Button onClick={close}>Cancel</Button>
				<Button variant="contained" disableElevation disabled={!target || !option} onClick={confirm}>
					Link
				</Button>
			</DialogActions>
		</Dialog>
	)
}
