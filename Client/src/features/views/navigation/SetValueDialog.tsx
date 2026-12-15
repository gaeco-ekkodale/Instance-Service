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
	Alert,
	Autocomplete,
	Button,
	Checkbox,
	Dialog,
	DialogActions,
	DialogContent,
	DialogTitle,
	FormControlLabel,
	Stack,
	TextField,
	Typography,
} from '@mui/material'
import { useMemo, useState } from 'react'
import type {
	InstanceService_Api_Dto_BrowseItem as BrowseItem,
	InstanceService_Api_Dto_ClassificationSchema as ClassificationSchema,
	InstanceService_Api_Services_LockState as LockState,
	InstanceService_Api_Dto_SchemaProperty as SchemaProperty,
} from '../../../services/instance'
import type { PageDraft } from './usePageDraft'
import { displayValue, validate } from './propertyFormat'
import { PropertyInput } from './PropertyValue'

interface SetValueDialogProps {
	open: boolean
	onClose: () => void
	items: BrowseItem[]
	schemas: Map<string, ClassificationSchema>
	locks: Map<string, LockState>
	draft: PageDraft
}

/**
 * Writes one value into several elements at once, into the page draft. Offered are the writable
 * properties all selected elements share; elements someone else is editing are skipped and named.
 */
export function SetValueDialog({ open, onClose, items, schemas, locks, draft }: Readonly<SetValueDialogProps>) {
	const [property, setProperty] = useState<SchemaProperty | null>(null)
	const [value, setValue] = useState('')
	const [onlyEmpty, setOnlyEmpty] = useState(false)

	const shared = useMemo(() => {
		const perClass = [...new Set(items.map(item => item.classificationId ?? ''))].map(
			id => new Map((schemas.get(id)?.properties ?? []).filter(p => p.isWritable).map(p => [p.id!, p])),
		)
		if (!perClass.length) return []
		return [...perClass[0].values()].filter(p => perClass.every(map => map.has(p.id!)))
	}, [items, schemas])

	const current = (item: BrowseItem) =>
		property?.id ? (draft.getValue(item.id!, property.id) ?? item.properties?.[property.id] ?? '') : ''

	const currentValues = useMemo(() => new Set(items.map(current)), [items, property, draft.values]) // eslint-disable-line react-hooks/exhaustive-deps
	const lockedByOthers = items.filter(item => locks.get(item.id!) && !locks.get(item.id!)!.isOwn)
	const targets = items.filter(item => !lockedByOthers.includes(item) && (!onlyEmpty || current(item) === ''))

	const apply = () => {
		if (!property?.id) return
		targets.forEach(item => draft.setValue(item.id!, property.id!, value, item.properties?.[property.id!] ?? '', item.version))
		setProperty(null)
		setValue('')
		onClose()
	}

	return (
		<Dialog open={open} onClose={onClose} maxWidth="xs" fullWidth>
			<DialogTitle>Set value for {items.length} elements</DialogTitle>
			<DialogContent>
				<Stack spacing={2} sx={{ pt: 1 }}>
					<Autocomplete
						options={shared}
						groupBy={option => option.propertySetName ?? ''}
						getOptionLabel={option => option.name ?? ''}
						value={property}
						onChange={(_event, next) => {
							setProperty(next)
							setValue('')
						}}
						renderInput={params => <TextField {...params} size="small" label="Property" autoFocus />}
						noOptionsText="The selected elements share no property you may write."
					/>
					{property && (
						<>
							<Typography variant="body2" color="text.secondary">
								Current value:{' '}
								{currentValues.size > 1 ? 'mixed' : displayValue(property, [...currentValues][0]) || 'not recorded'}
							</Typography>
							<PropertyInput property={property} value={value} onChange={setValue} label="New value" />
							<FormControlLabel
								control={<Checkbox size="small" checked={onlyEmpty} onChange={event => setOnlyEmpty(event.target.checked)} />}
								label="Only fill empty values"
							/>
						</>
					)}
					{lockedByOthers.length > 0 && (
						<Alert severity="warning">
							Skipped, being edited by others: {lockedByOthers.map(item => `${item.name} (${locks.get(item.id!)?.userName})`).join(', ')}
						</Alert>
					)}
				</Stack>
			</DialogContent>
			<DialogActions>
				<Button variant="outlined" onClick={onClose}>Cancel</Button>
				<Button variant="contained" disabled={!property || !!validate(property, value) || targets.length === 0} onClick={apply}>
					Set for {targets.length}
				</Button>
			</DialogActions>
		</Dialog>
	)
}
