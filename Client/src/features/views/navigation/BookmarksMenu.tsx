// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import BookmarkIcon from '@mui/icons-material/BookmarksOutlined'
import DeleteIcon from '@mui/icons-material/DeleteOutlined'
import EditIcon from '@mui/icons-material/EditOutlined'
import FilterListIcon from '@mui/icons-material/FilterList'
import { Divider, IconButton, ListItemIcon, ListItemText, Menu, MenuItem, TextField, Tooltip, Typography } from '@mui/material'
import { useState } from 'react'
import type { Bookmark } from './navigationState'

interface BookmarksMenuProps {
	bookmarks: Bookmark[]
	onOpen: (bookmark: Bookmark) => void
	onAddCurrent?: () => void
	onRename: (id: string, name: string) => void
	onRemove: (id: string) => void
}

/**
 * The bookmark list: elements and saved lists (path, tab, filters and grouping). Opening an
 * entry restores what was saved; entries can be renamed and removed.
 */
export function BookmarksMenu({ bookmarks, onOpen, onAddCurrent, onRename, onRemove }: Readonly<BookmarksMenuProps>) {
	const [anchor, setAnchor] = useState<HTMLElement | null>(null)
	const [renaming, setRenaming] = useState<string | null>(null)
	const [name, setName] = useState('')

	return (
		<>
			<Tooltip title="Bookmarks">
				<IconButton size="small" onClick={event => setAnchor(event.currentTarget)} aria-label="bookmarks">
					<BookmarkIcon fontSize="small" />
				</IconButton>
			</Tooltip>
			<Menu anchorEl={anchor} open={!!anchor} onClose={() => setAnchor(null)} slotProps={{ paper: { sx: { minWidth: 300 } } }}>
				{onAddCurrent && (
					<MenuItem
						onClick={() => {
							onAddCurrent()
							setAnchor(null)
						}}
					>
						Bookmark this element
					</MenuItem>
				)}
				{onAddCurrent && <Divider />}
				{bookmarks.length === 0 && (
					<Typography variant="body2" color="text.secondary" sx={{ px: 2, py: 1 }}>
						No bookmarks yet. Save an element or a filtered list.
					</Typography>
				)}
				{bookmarks.map(bookmark =>
					renaming === bookmark.id ? (
						<MenuItem key={bookmark.id} onKeyDown={event => event.stopPropagation()}>
							<TextField
								size="small"
								autoFocus
								value={name}
								onChange={event => setName(event.target.value)}
								onKeyDown={event => {
									if (event.key === 'Enter' && name.trim()) {
										onRename(bookmark.id, name.trim())
										setRenaming(null)
									}
									if (event.key === 'Escape') setRenaming(null)
								}}
								onBlur={() => setRenaming(null)}
							/>
						</MenuItem>
					) : (
						<MenuItem
							key={bookmark.id}
							onClick={() => {
								onOpen(bookmark)
								setAnchor(null)
							}}
						>
							{bookmark.list && (
								<ListItemIcon>
									<FilterListIcon fontSize="small" />
								</ListItemIcon>
							)}
							<ListItemText primary={bookmark.name} secondary={bookmark.list ? 'Saved list' : 'Element'} />
							<IconButton
								size="small"
								aria-label="rename"
								onClick={event => {
									event.stopPropagation()
									setName(bookmark.name)
									setRenaming(bookmark.id)
								}}
							>
								<EditIcon fontSize="small" />
							</IconButton>
							<IconButton
								size="small"
								aria-label="remove"
								onClick={event => {
									event.stopPropagation()
									onRemove(bookmark.id)
								}}
							>
								<DeleteIcon fontSize="small" />
							</IconButton>
						</MenuItem>
					),
				)}
			</Menu>
		</>
	)
}
