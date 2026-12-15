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
	Autocomplete,
	Button,
	Checkbox,
	Dialog,
	DialogActions,
	DialogContent,
	DialogTitle,
	FormControlLabel,
	MenuItem,
	Stack,
	TextField,
	Typography,
} from '@mui/material'
import { useMemo, useState } from 'react'
import {
	Guideline_Model_Enums_StorageType as StorageType,
	InstanceService_Domain_Models_Navigation_FilterOperator as FilterOperator,
	type InstanceService_Api_Dto_BrowseQuery as BrowseQuery,
	type InstanceService_Api_Dto_SchemaProperty as SchemaProperty,
	type InstanceService_Domain_Models_Navigation_PropertyFilter as PropertyFilter,
} from '../../../services/instance'
import { useBrowse } from './navigationApi'
import { displayValue, operatorLabels, operatorsFor } from './propertyFormat'

interface FilterDialogProps {
	open: boolean
	onClose: () => void
	onAdd: (filter: PropertyFilter) => void
	/** The readable properties of the listed classifications. */
	properties: SchemaProperty[]
	/** The list as it is, to count the values of the chosen property in it. */
	baseQuery: BrowseQuery
	useCaseId: string
}

/**
 * Adds a filter on any readable property: the property first, then a condition that fits its
 * data type. Value lists show how often each value occurs in the list.
 */
export function FilterDialog({ open, onClose, onAdd, properties, baseQuery, useCaseId }: Readonly<FilterDialogProps>) {
	const [property, setProperty] = useState<SchemaProperty | null>(null)
	const [operator, setOperator] = useState<FilterOperator>(FilterOperator.In)
	const [values, setValues] = useState<string[]>([])
	const [text, setText] = useState('')

	const countQuery = useMemo(
		() => (property?.id ? { ...baseQuery, skip: 0, take: 0, countValuesOf: [property.id] } : null),
		[baseQuery, property],
	)
	const { data: counted } = useBrowse(open ? useCaseId : null, countQuery)
	const valueCounts = property?.id ? (counted?.valueCounts?.[property.id] ?? []) : []

	const choose = (next: SchemaProperty | null) => {
		setProperty(next)
		setOperator(next ? operatorsFor(next)[0] : FilterOperator.In)
		setValues([])
		setText('')
	}

	const listsValues = operator === FilterOperator.In || operator === FilterOperator.NotIn
	const needsText = !listsValues && operator !== FilterOperator.Recorded && operator !== FilterOperator.NotRecorded
	const complete = !!property?.id && (listsValues ? values.length > 0 : !needsText || text.trim() !== '')

	const add = () => {
		if (!property?.id) return
		onAdd({ propertyId: property.id, operator, values: listsValues ? values : needsText ? [text.trim()] : [] })
		choose(null)
		onClose()
	}

	return (
		<Dialog open={open} onClose={onClose} maxWidth="xs" fullWidth>
			<DialogTitle>Add filter</DialogTitle>
			<DialogContent>
				<Stack spacing={2} sx={{ pt: 1 }}>
					<Autocomplete
						options={properties}
						groupBy={option => option.propertySetName ?? ''}
						getOptionLabel={option => option.name ?? option.id ?? ''}
						value={property}
						onChange={(_event, next) => choose(next)}
						renderInput={params => <TextField {...params} label="Property" size="small" autoFocus />}
					/>
					{property && (
						<TextField select size="small" label="Condition" value={operator} onChange={event => setOperator(event.target.value as FilterOperator)}>
							{operatorsFor(property).map(candidate => (
								<MenuItem key={candidate} value={candidate}>
									{operatorLabels[candidate]}
								</MenuItem>
							))}
						</TextField>
					)}
					{property && listsValues && (
						<Stack sx={{ maxHeight: 280, overflowY: 'auto' }}>
							{valueCounts.length === 0 && (
								<Typography variant="body2" color="text.secondary">
									No values recorded in this list.
								</Typography>
							)}
							{valueCounts
								.filter(entry => entry.value !== null && entry.value !== undefined)
								.map(entry => (
									<FormControlLabel
										key={entry.value}
										control={
											<Checkbox
												size="small"
												checked={values.includes(entry.value!)}
												onChange={event =>
													setValues(current => (event.target.checked ? [...current, entry.value!] : current.filter(value => value !== entry.value)))
												}
											/>
										}
										label={`${displayValue(property, entry.value!)} (${entry.count})`}
									/>
								))}
						</Stack>
					)}
					{property && needsText && (
						<TextField
							size="small"
							label="Value"
							type={property.storageType === StorageType.Date ? 'date' : 'text'}
							value={text}
							onChange={event => setText(event.target.value)}
							slotProps={{ inputLabel: { shrink: true } }}
						/>
					)}
				</Stack>
			</DialogContent>
			<DialogActions>
				<Button variant="outlined" onClick={onClose}>Cancel</Button>
				<Button variant="contained" disabled={!complete} onClick={add}>
					Add
				</Button>
			</DialogActions>
		</Dialog>
	)
}
