// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Alert, Button, Dialog, DialogActions, DialogContent, DialogTitle, List, ListItem, ListItemText } from '@mui/material'
import { useQueries } from '@tanstack/react-query'
import { useState } from 'react'
import { NavigationService, type InstanceService_Api_Dto_BrowseItem as BrowseItem } from '../../../services/instance'
import { deleteInstancesTracked } from '../../graphWrites/trackedWrites'

interface DeleteDialogProps {
	open: boolean
	onClose: () => void
	useCaseId: string
	items: BrowseItem[]
	onDeleted: (ids: string[]) => void
}

/**
 * Asks before deleting elements and names what goes with them: each element with the number of its
 * relations. An element another source, e.g. an import, still delivers stays, and a notice says so
 * once the delete is handled (see deleteInstancesTracked). The service applies the rule of the graph
 * view (a delete right and no read-only values) and refuses a request with an element another user
 * is editing.
 */
export function DeleteDialog({ open, onClose, useCaseId, items, onDeleted }: Readonly<DeleteDialogProps>) {
	const [busy, setBusy] = useState(false)
	const [failed, setFailed] = useState(false)

	const counts = useQueries({
		queries: items.map(item => ({
			queryKey: ['navRelationCounts', useCaseId, item.id],
			queryFn: () => NavigationService.getRelationCounts(useCaseId, item.id!),
			enabled: open,
		})),
	})

	const relationsOf = (index: number) =>
		(counts[index]?.data ?? []).map(count => `${count.count} × ${count.label || count.predicateUri}`).join(', ') || 'no relations'

	const remove = async () => {
		setBusy(true)
		const notSent = await deleteInstancesTracked(useCaseId, items.map(item => item.id!))
		setBusy(false)
		const sent = items.map(item => item.id!).filter(id => !notSent.includes(id))
		onDeleted(sent)
		if (notSent.length) setFailed(true)
		else onClose()
	}

	const close = () => {
		setFailed(false)
		onClose()
	}

	return (
		<Dialog open={open} onClose={close} maxWidth="sm" fullWidth>
			<DialogTitle>Delete {items.length === 1 ? items[0].name : `${items.length} elements`}?</DialogTitle>
			<DialogContent>
				<Alert severity="info" sx={{ mb: 1 }}>
					The elements are deleted with their relations. An element another source, e.g. an import, still delivers stays and can only be deleted there.
				</Alert>
				<List dense sx={{ maxHeight: 300, overflowY: 'auto' }}>
					{items.map((item, index) => (
						<ListItem key={item.id}>
							<ListItemText primary={item.name || item.id} secondary={relationsOf(index)} />
						</ListItem>
					))}
				</List>
				{failed && <Alert severity="error">Some elements could not be deleted: your rights do not allow it, a read-only value is set, or someone else is editing them.</Alert>}
			</DialogContent>
			<DialogActions>
				<Button variant="outlined" onClick={close}>
					Cancel
				</Button>
				<Button color="error" variant="contained" disabled={busy || failed} onClick={remove}>
					Delete
				</Button>
			</DialogActions>
		</Dialog>
	)
}
