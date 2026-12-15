// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Fragment, useMemo, useState } from 'react'
import {
	Box,
	Button,
	Chip,
	IconButton,
	List,
	ListItem,
	ListItemButton,
	ListSubheader,
	Popover,
	Tooltip,
} from '@mui/material'
import SaveOutlinedIcon from '@mui/icons-material/SaveOutlined'
import UndoOutlinedIcon from '@mui/icons-material/UndoOutlined'
import { useInstances } from '../instances/instancesContext'
import { INSTANCE_NAME_FIELD, type InstanceEdits } from '../instances/useInstanceEdits'

/** The page's buffered edits, saved or dropped in the header. */
export const PendingChanges = ({ compact = false }: Readonly<{ compact?: boolean }>) => {
	const { instanceData: instances, edits } = useInstances()

	const nameById = useMemo(
		() => new Map(instances.filter(instance => instance.id).map(instance => [instance.id!, instance.name])),
		[instances],
	)

	return <PendingChangesControls edits={edits} nameOf={id => nameById.get(id)} compact={compact} />
}

interface PendingChangesControlsProps {
	edits: InstanceEdits
	/** The stored name of an instance, if known. */
	nameOf: (instanceId: string) => string | null | undefined
	/** Only the count on the chip and an icon to discard, for a narrow bar. */
	compact?: boolean
	/** Makes the instances of the list clickable. */
	onShowInstance?: (instanceId: string) => void
}

/**
 * Shows how many instance edits are buffered and lets them be saved or dropped. The chip
 * opens a list of them, because an edit of the dialog has no column in the unfiltered
 * table and would otherwise only show up as a number.
 * Renders nothing while there is nothing to save.
 */
export const PendingChangesControls = ({ edits, nameOf, compact = false, onShowInstance }: Readonly<PendingChangesControlsProps>) => {
	const { pendingCount, isSaving, save, discard, editedInstanceIds, getEdit, getInstanceEdits, discardInstance } =
		edits
	const [detailsAnchor, setDetailsAnchor] = useState<HTMLElement | null>(null)

	if (pendingCount === 0) return null

	const instanceName = (instanceId: string) => getEdit(instanceId, INSTANCE_NAME_FIELD) || nameOf(instanceId) || instanceId
	const countLabel = pendingCount === 1 ? '1 unsaved change' : `${pendingCount} unsaved changes`

	return (
		<Box className="flex shrink-0 items-center gap-1">
			<Tooltip title={compact ? `${countLabel}; show them` : 'Show the buffered changes'}>
				<Chip
					size="small"
					color="warning"
					clickable
					onClick={event => setDetailsAnchor(event.currentTarget)}
					label={compact ? pendingCount.toLocaleString() : countLabel}
				/>
			</Tooltip>
			<Button
				size="small"
				variant="contained"
				color="primary"
				startIcon={<SaveOutlinedIcon />}
				disabled={isSaving}
				onClick={save}
			>
				Save
			</Button>
			{compact ? (
				<Tooltip title="Discard">
					<span>
						<IconButton size="small" aria-label="Discard" disabled={isSaving} onClick={discard}>
							<UndoOutlinedIcon fontSize="small" />
						</IconButton>
					</span>
				</Tooltip>
			) : (
				<Button
					size="small"
					variant="outlined"
					startIcon={<UndoOutlinedIcon />}
					disabled={isSaving}
					onClick={discard}
				>
					Discard
				</Button>
			)}

			<Popover
				open={!!detailsAnchor}
				anchorEl={detailsAnchor}
				onClose={() => setDetailsAnchor(null)}
				anchorOrigin={{ vertical: 'bottom', horizontal: 'left' }}
			>
				{/* One line per field, the instance names sticky while scrolling through many. */}
				<List dense disablePadding className="max-h-96 w-96 max-w-[calc(100vw-32px)] overflow-auto">
					{[...editedInstanceIds].map(instanceId => (
						<Fragment key={instanceId}>
							<ListSubheader className="flex items-center justify-between gap-2">
								{onShowInstance ? (
									<ListItemButton
										dense
										sx={{ minWidth: 0, px: 0, '&:hover': { bgcolor: 'transparent', textDecoration: 'underline' } }}
										onClick={() => {
											setDetailsAnchor(null)
											onShowInstance(instanceId)
										}}
									>
										<span className="truncate">{instanceName(instanceId)}</span>
									</ListItemButton>
								) : (
									<span className="truncate">{instanceName(instanceId)}</span>
								)}
								<Tooltip title="Revert this instance">
									<IconButton size="small" onClick={() => discardInstance(instanceId)}>
										<UndoOutlinedIcon fontSize="small" />
									</IconButton>
								</Tooltip>
							</ListSubheader>
							{Object.entries(getInstanceEdits(instanceId)).map(([field, value]) => (
								<ListItem key={field} className="flex justify-between gap-4 text-xs">
									<span className="min-w-0 truncate text-gray-500">{field}</span>
									<span className="min-w-0 truncate">{value || '—'}</span>
								</ListItem>
							))}
						</Fragment>
					))}
				</List>
			</Popover>
		</Box>
	)
}
