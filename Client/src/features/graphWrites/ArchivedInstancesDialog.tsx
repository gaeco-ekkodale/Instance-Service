// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import {
	Box,
	Button,
	Chip,
	Dialog,
	DialogActions,
	DialogContent,
	DialogTitle,
	IconButton,
	LinearProgress,
	List,
	ListItem,
	ListItemText,
	Tooltip,
	Typography,
} from '@mui/material'
import Inventory2OutlinedIcon from '@mui/icons-material/Inventory2Outlined'
import RestoreOutlinedIcon from '@mui/icons-material/RestoreOutlined'
import SyncIcon from '@mui/icons-material/Sync'
import { notify } from '../progress/progressBoard'
import {
	InstanceService_Api_Dto_Metadata as Metadata,
	InstancesService,
} from '../../services/instance'
import { apiErrorMessage } from '../../utils/apiErrorMessage'
import { graphWrites, useApplyingInstanceIds } from './graphWrites'

/** The query of the archived instances; refetched with the other instance queries. */
export const ARCHIVED_QUERY_KEY = 'archivedInstances'

/**
 * Lists the archived instances of the use case and restores them. Archived instances keep their
 * values but are left out of the graph, the tables and the search. The event router restores an
 * instance archived in this module; restoring one another source archived leaves it archived, with a
 * conflict to resolve in the router. One its sources withdrew comes back when a source delivers it
 * again.
 */
export const ArchivedInstances = ({ useCaseId }: Readonly<{ useCaseId?: string | null }>) => {
	const [open, setOpen] = useState(false)

	return (
		<>
			<Tooltip title="Archived instances">
				<span>
					<IconButton color="inherit" aria-label="archived instances" disabled={!useCaseId} onClick={() => setOpen(true)}>
						<Inventory2OutlinedIcon />
					</IconButton>
				</span>
			</Tooltip>
			{open && useCaseId && <ArchivedInstancesDialog useCaseId={useCaseId} onClose={() => setOpen(false)} />}
		</>
	)
}

const ArchivedInstancesDialog = ({ useCaseId, onClose }: Readonly<{ useCaseId: string; onClose: () => void }>) => {
	const applying = useApplyingInstanceIds()
	const { data: archived = [], isLoading } = useQuery({
		queryKey: [ARCHIVED_QUERY_KEY, useCaseId],
		queryFn: () => InstancesService.getArchivedInstances(useCaseId),
	})

	const restore = async (instance: Metadata) => {
		if (!instance.id) return
		const label = instance.name || instance.id
		try {
			const response = await InstancesService.restoreInstance(useCaseId, instance.id, instance.version)
			graphWrites.track(response, { instanceIds: [instance.id] })
			notify({ severity: 'info', title: `${label}: being restored` })
		} catch (error) {
			notify({
				severity: 'error',
				title: apiErrorMessage(error, `${label} could not be restored`),
			})
		}
	}

	return (
		<Dialog open onClose={onClose} maxWidth="sm" fullWidth>
			<DialogTitle>Archived instances</DialogTitle>
			<DialogContent dividers className="min-h-40">
				{isLoading && <LinearProgress />}
				{!isLoading && archived.length === 0 && (
					<Typography variant="body2" color="text.secondary">
						No instance of this use case is archived.
					</Typography>
				)}
				<List dense disablePadding>
					{archived.map(instance => (
						<ListItem
							key={instance.id}
							divider
							secondaryAction={
								instance.id && applying.has(instance.id) ? (
									<Chip size="small" label="Being applied" />
								) : (
									<Button size="small" startIcon={<RestoreOutlinedIcon />} onClick={() => restore(instance)}>
										Restore
									</Button>
								)
							}
						>
							<ListItemText
								primary={instance.name || instance.id}
								secondary={
									<Box component="span" className="flex gap-2">
										<span>{instance.classificationName || instance.classificationId}</span>
										{instance.archivedAt && (
											<span>
												archived {new Date(instance.archivedAt).toLocaleString()}
												{instance.archivedBy && ` by ${instance.archivedBy}`}
											</span>
										)}
									</Box>
								}
							/>
						</ListItem>
					))}
				</List>
			</DialogContent>
			<DialogActions>
				<Button variant="contained" color="secondary" onClick={onClose}>
					Close
				</Button>
			</DialogActions>
		</Dialog>
	)
}

/**
 * How many changes of this browser the event router has not decided on yet. Nothing while none;
 * compact, only the number.
 */
export const ApplyingChanges = ({ compact = false }: Readonly<{ compact?: boolean }>) => {
	const applying = useApplyingInstanceIds()
	if (applying.size === 0) return null

	const label = applying.size === 1 ? '1 instance being applied' : `${applying.size} instances being applied`
	return (
		<Tooltip title={compact ? `${label}: saved and waiting for the event router` : 'Saved and waiting for the event router to apply them'}>
			<Chip
				size="small"
				variant="outlined"
				icon={compact ? <SyncIcon /> : undefined}
				label={compact ? applying.size.toLocaleString() : label}
			/>
		</Tooltip>
	)
}
