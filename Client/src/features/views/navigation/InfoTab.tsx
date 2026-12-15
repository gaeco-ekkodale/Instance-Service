// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import EditIcon from '@mui/icons-material/EditOutlined'
import WarningIcon from '@mui/icons-material/WarningAmber'
import { Accordion, AccordionDetails, AccordionSummary, Alert, Box, FormControlLabel, Stack, Switch, ToggleButton, Tooltip, Typography } from '@mui/material'
import ExpandMoreIcon from '@mui/icons-material/ExpandMore'
import { useMemo, useState } from 'react'
import { useGetInstance } from '../../../hooks'
import type { InstanceService_Api_Dto_ClassificationSchema as ClassificationSchema } from '../../../services/instance'
import GuidelinePropertyEditor from '../../instanceEditor/GuidelinePropertyEditor'
import { pendingSx } from '../../instances/pendingSx'
import { useUserSetting } from './navigationState'
import { displayValue, fromEditorValue, toEditorValue, toMetadataProperty } from './propertyFormat'
import type { PageDraft } from './usePageDraft'

interface InfoTabProps {
	useCaseId: string
	instanceId: string
	schema: ClassificationSchema | undefined
	draft: PageDraft
	/** Someone else is editing the element: no editors. */
	lockedBy?: string
}

/**
 * The recorded properties of the element, grouped by the property sets of the guideline; a switch,
 * kept per user, adds the empty ones, which read "not recorded". Each value shows where it comes
 * from, as the event router names its source (the module, e.g. an import with its file); open
 * mandatory fields are marked. In edit mode the instance editor's property form edits the writable
 * values into the page draft.
 */
export function InfoTab({ useCaseId, instanceId, schema, draft, lockedBy }: Readonly<InfoTabProps>) {
	const { data: metadata } = useGetInstance(instanceId, useCaseId)
	const classificationId = metadata?.classificationId ?? null
	const [showEmpty, setShowEmpty] = useUserSetting('info.showEmpty', false)
	const [editingChosen, setEditing] = useState(false)
	// Someone else took the element: the editors close.
	const editing = editingChosen && !lockedBy

	const stored = useMemo(
		() => new Map((metadata?.properties ?? []).map(property => [property.id ?? '', property.value ?? ''])),
		[metadata],
	)
	const origin = useMemo(
		() => new Map((metadata?.properties ?? []).filter(property => property.source).map(property => [property.id ?? '', property.source!])),
		[metadata],
	)

	const groups = useMemo(() => {
		const byGroup = new Map<string, NonNullable<ClassificationSchema['properties']>>()
		for (const property of schema?.properties ?? []) {
			const group = property.propertySetName || 'General'
			byGroup.set(group, [...(byGroup.get(group) ?? []), property])
		}
		return [...byGroup.entries()]
	}, [schema])

	const valueOf = (id: string) => draft.getValue(instanceId, id) ?? stored.get(id) ?? ''
	const openRequired = (schema?.properties ?? []).filter(property => property.isRequired && !valueOf(property.id ?? ''))
	const total = schema?.properties?.length ?? 0
	const filled = (schema?.properties ?? []).filter(property => valueOf(property.id ?? '')).length
	const shownGroups = showEmpty
		? groups
		: groups.flatMap(([group, properties]) => {
				const withValue = properties.filter(property => valueOf(property.id ?? ''))
				return withValue.length > 0 ? [[group, withValue] as const] : []
			})

	// The property form of the instance editor works by property name.
	const editorProperties = useMemo(() => (schema?.properties ?? []).map(property => toMetadataProperty(property)), [schema])
	const editorValues = useMemo(
		() =>
			Object.fromEntries(
				(schema?.properties ?? []).map(property => [
					property.name ?? '',
					toEditorValue(property, draft.getValue(instanceId, property.id ?? '') ?? stored.get(property.id ?? '') ?? ''),
				]),
			),
		// draft.values changes with every edit of the draft.
		// eslint-disable-next-line react-hooks/exhaustive-deps
		[schema, stored, draft.values, instanceId],
	)
	const pendingNames = new Set(
		(schema?.properties ?? []).filter(property => draft.getValue(instanceId, property.id ?? '') !== undefined).map(property => property.name ?? ''),
	)
	const applyEditor = (values: Record<string, unknown>) => {
		for (const property of schema?.properties ?? []) {
			if (!property.isWritable || !property.id || !property.name) continue
			const next = fromEditorValue(values[property.name])
			if (next !== toEditorValue(property, valueOf(property.id))) draft.setValue(instanceId, property.id, next, stored.get(property.id) ?? '', metadata?.version)
		}
	}

	return (
		<Box sx={{ p: 2, overflowY: 'auto', height: '100%' }}>
			<Stack direction="row" spacing={1} sx={{ mb: 1, alignItems: 'center' }}>
				{openRequired.length > 0 && (
					<Alert severity="warning" icon={<WarningIcon fontSize="small" />} sx={{ py: 0, flex: 1 }}>
						{openRequired.length} mandatory field{openRequired.length === 1 ? '' : 's'} open: {openRequired.map(property => property.name).join(', ')}
					</Alert>
				)}
				<Box sx={{ flex: 1 }} />
				{!editing && total > 0 && (
					<FormControlLabel
						control={<Switch size="small" checked={showEmpty} onChange={event => setShowEmpty(event.target.checked)} />}
						label={
							<Typography variant="body2" color="text.secondary">
								Show empty ({total - filled}) · {filled} of {total} recorded
							</Typography>
						}
					/>
				)}
				<Tooltip title={lockedBy ? `Being edited by ${lockedBy}` : ''}>
					<span>
						<ToggleButton size="small" value="edit" selected={editing} disabled={!!lockedBy} onChange={() => setEditing(!editing)}>
							<EditIcon fontSize="small" sx={{ mr: 0.5 }} /> Edit
						</ToggleButton>
					</span>
				</Tooltip>
			</Stack>

			{editing && classificationId ? (
				<GuidelinePropertyEditor
					classificationId={classificationId}
					useCaseId={useCaseId}
					currentValues={editorValues}
					onPropertiesChange={applyEditor}
					metadataProperties={editorProperties}
					pendingProperties={pendingNames}
				/>
			) : (
				<>
				{shownGroups.map(([group, properties]) => (
					<Accordion key={group} defaultExpanded disableGutters variant="outlined">
						<AccordionSummary expandIcon={<ExpandMoreIcon />}>
							<Typography variant="subtitle2">{group}</Typography>
						</AccordionSummary>
						<AccordionDetails>
							<Box sx={{ display: 'grid', gridTemplateColumns: 'minmax(160px, 1fr) 2fr minmax(160px, 1fr)', columnGap: 2, rowGap: 1, alignItems: 'center' }}>
								{properties.map(property => {
									const id = property.id ?? ''
									const value = valueOf(id)
									const drafted = draft.getValue(instanceId, id) !== undefined
									const from = origin.get(id)
									const missingRequired = property.isRequired && !value
									return (
										<Box key={id} sx={{ display: 'contents' }}>
											<Typography variant="body2" color={missingRequired ? 'warning.main' : 'text.secondary'}>
												{property.name}
												{property.isRequired && ' *'}
											</Typography>
											<Box>
												<Typography variant="body2" sx={drafted ? pendingSx : undefined} color={value ? 'text.primary' : 'text.disabled'}>
													{displayValue(property, value) || 'not recorded'}
												</Typography>
											</Box>
											<Typography variant="caption" color="text.secondary">
												{from && value ? `from ${from}` : ''}
											</Typography>
										</Box>
									)
								})}
							</Box>
						</AccordionDetails>
					</Accordion>
				))}
				</>
			)}
			{groups.length === 0 && (
				<Typography variant="body2" color="text.secondary">
					No properties you may read.
				</Typography>
			)}
			{!editing && groups.length > 0 && shownGroups.length === 0 && (
				<Typography variant="body2" color="text.secondary">
					No values recorded yet.
				</Typography>
			)}
		</Box>
	)
}
