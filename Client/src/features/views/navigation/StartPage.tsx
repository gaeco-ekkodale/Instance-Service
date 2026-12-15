// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import BookmarkIcon from '@mui/icons-material/BookmarkBorder'
import StarIcon from '@mui/icons-material/Star'
import StarBorderIcon from '@mui/icons-material/StarBorder'
import {
	Alert,
	Box,
	Button,
	CircularProgress,
	FormControlLabel,
	IconButton,
	List,
	ListItemButton,
	ListItemIcon,
	ListItemText,
	ListSubheader,
	Stack,
	Switch,
	TextField,
	Tooltip,
	Typography,
} from '@mui/material'
import { useMemo, useState, type MouseEvent } from 'react'
import { useClassificationCounts } from './navigationApi'
import { useUserSetting, type Bookmark } from './navigationState'

interface StartPageProps {
	useCaseId: string
	onOpenClassification: (classificationId: string) => void
	bookmarks: Bookmark[]
	onOpenBookmark: (bookmark: Bookmark) => void
}

interface Entry {
	id: string
	name: string
	count: number
}

/**
 * Where a walk starts, on one page: the user's favorite classifications and bookmarks first, then
 * every classification the user may read, grouped by guideline with the number of its elements.
 * Favorites are kept per user and use case: where to start is a personal choice, not a property
 * of the use case. The search filters both. Classifications without elements are hidden by
 * default: a use case allows far more of them than it holds data for, and a walk starts at data.
 * Shown again with the switch, e.g. to add the first element of a classification.
 */
export function StartPage({ useCaseId, onOpenClassification, bookmarks, onOpenBookmark }: Readonly<StartPageProps>) {
	const [favorites, setFavorites] = useUserSetting<string[]>(`favorites.${useCaseId}`, [])
	const { data: counts, isLoading, isError } = useClassificationCounts(useCaseId)
	const [search, setSearch] = useState('')
	const [withDataOnly, setWithDataOnly] = useUserSetting<boolean>('startWithDataOnly', true)

	const matches = (name: string) => !search || name.toLowerCase().includes(search.toLowerCase())
	const byId = useMemo(() => new Map((counts ?? []).map(count => [count.classificationId ?? '', count])), [counts])
	const isFavorite = (id: string) => favorites.includes(id)
	const toggleFavorite = (event: MouseEvent, id: string) => {
		event.stopPropagation()
		setFavorites(isFavorite(id) ? favorites.filter(favorite => favorite !== id) : [...favorites, id])
	}

	const withData = useMemo(() => (counts ?? []).filter(count => (count.count ?? 0) > 0).length, [counts])

	const groups = useMemo(() => {
		// Every classification the user may read counts, grouped by its guideline.
		const byGuideline = new Map<string, Entry[]>()
		for (const count of counts ?? []) {
			const id = count.classificationId ?? ''
			const name = count.name || id
			if (withDataOnly && !count.count) continue
			if (search && !name.toLowerCase().includes(search.toLowerCase())) continue
			const group = count.guidelineName || 'Other'
			byGuideline.set(group, [...(byGuideline.get(group) ?? []), { id, name, count: count.count ?? 0 }])
		}
		byGuideline.forEach(entries => entries.sort((a, b) => a.name.localeCompare(b.name)))
		return [...byGuideline.entries()].sort(([a], [b]) => a.localeCompare(b))
	}, [counts, search, withDataOnly])

	// Favorites the user may no longer read (rights changed) stay stored but are not offered. They
	// are shown with and without elements: the user chose them.
	const favoriteEntries = favorites
		.filter(id => byId.has(id))
		.map(id => ({ id, name: byId.get(id)?.name || id, count: byId.get(id)?.count ?? 0 }))
		.filter(entry => matches(entry.name))
		.sort((a, b) => a.name.localeCompare(b.name))
	const bookmarkEntries = bookmarks.filter(bookmark => matches(bookmark.name))

	const star = (id: string) => (
		<Tooltip title={isFavorite(id) ? 'Remove from favorites' : 'Add to favorites'}>
			<IconButton size="small" edge="end" onClick={event => toggleFavorite(event, id)} aria-label={isFavorite(id) ? 'Remove from favorites' : 'Add to favorites'}>
				{isFavorite(id) ? <StarIcon fontSize="small" color="warning" /> : <StarBorderIcon fontSize="small" />}
			</IconButton>
		</Tooltip>
	)

	// The identifier only on hover: the names tell the classifications apart.
	const entryButton = (entry: Entry) => (
		<ListItemButton key={entry.id} onClick={() => onOpenClassification(entry.id)} title={entry.id}>
			<ListItemText primary={entry.name} />
			<Typography variant="body2" color={entry.count ? 'text.secondary' : 'text.disabled'} sx={{ mr: 1.5, fontVariantNumeric: 'tabular-nums' }}>
				{entry.count}
			</Typography>
			{star(entry.id)}
		</ListItemButton>
	)

	return (
		<Box sx={{ display: 'flex', flexDirection: 'column', height: '100%', minHeight: 0 }}>
			<Stack direction="row" spacing={2} sx={{ px: 2, py: 1.5, alignItems: 'center', flexWrap: 'wrap', rowGap: 1, borderBottom: 1, borderColor: 'divider' }}>
				<TextField size="small" autoFocus placeholder="Search classifications" value={search} onChange={event => setSearch(event.target.value)} sx={{ minWidth: 280 }} />
				<FormControlLabel
					control={<Switch size="small" checked={withDataOnly} onChange={event => setWithDataOnly(event.target.checked)} />}
					label={<Typography variant="body2">Only with data</Typography>}
				/>
				{counts && (
					<Typography variant="caption" color="text.secondary">
						{withDataOnly ? `${withData} of ${counts.length} classifications have elements` : `${counts.length} classifications`}
					</Typography>
				)}
			</Stack>
			<Box sx={{ flex: 1, minHeight: 0, overflow: 'auto', px: 1 }}>
				{isLoading && (
					<Stack spacing={2} sx={{ alignItems: 'center', pt: 8 }}>
						<CircularProgress size={32} />
						<Typography variant="body2" color="text.secondary">
							Loading classifications…
						</Typography>
					</Stack>
				)}
				{isError && (
					<Alert severity="error" sx={{ m: 2 }}>
						The classifications could not be loaded.
					</Alert>
				)}
				{!isLoading && !isError && (
					<List dense sx={{ maxWidth: 720 }}>
						{(favoriteEntries.length > 0 || bookmarkEntries.length > 0) && (
							<li>
								<ul style={{ padding: 0 }}>
									<ListSubheader>Favorites</ListSubheader>
									{favoriteEntries.map(entryButton)}
									{bookmarkEntries.map(bookmark => (
										<ListItemButton key={bookmark.id} onClick={() => onOpenBookmark(bookmark)}>
											<ListItemIcon sx={{ minWidth: 32 }}>
												<BookmarkIcon fontSize="small" />
											</ListItemIcon>
											<ListItemText primary={bookmark.name} />
										</ListItemButton>
									))}
								</ul>
							</li>
						)}
						{groups.map(([group, entries]) => (
							<li key={group}>
								<ul style={{ padding: 0 }}>
									<ListSubheader>{group}</ListSubheader>
									{entries.map(entryButton)}
								</ul>
							</li>
						))}
						{groups.length === 0 && (
							<Alert
								severity="info"
								sx={{ m: 1 }}
								action={
									withDataOnly ? (
										<Button size="small" onClick={() => setWithDataOnly(false)}>
											Show all
										</Button>
									) : undefined
								}
							>
								{withDataOnly ? 'No classification with elements matches.' : 'No classification matches.'}
							</Alert>
						)}
					</List>
				)}
			</Box>
		</Box>
	)
}
