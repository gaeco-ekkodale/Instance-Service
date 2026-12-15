// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMemo, useState } from 'react';
import { useQuery, useQueryClient } from '@tanstack/react-query';
import { notify } from '../../../progress/progressBoard';
import { Alert, Box, Button, Chip, LinearProgress, Tooltip, Typography } from '@mui/material';
import DeleteOutlinedIcon from '@mui/icons-material/DeleteOutlined';
import UndoOutlinedIcon from '@mui/icons-material/UndoOutlined';
import {
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_MetadataProperty as MetadataProperty,
} from '../../../../services/instance';
import { hasWriteAccess } from '../../../../utils/relationRights';
import GuidelinePropertyEditor from '../../../instanceEditor/GuidelinePropertyEditor';
import { normalizeEditValue } from '../../../instances/useInstanceEdits';
import { FieldValues, MAX_BATCH, fieldsStep, loadMetadata, writeFields } from './stillActions';
import type { HistoryStep } from './useStillHistory';
import { WorkspacePanel } from './WorkspacePanel';

interface StillEditPanelProps {
	useCaseId: string;
	/** The selected instances, in the order they were selected. */
	instances: readonly Instance[];
	/** Clears the selection. */
	onClose: () => void;
	/** Selects only the given instances. */
	onNarrow: (instanceIds: string[]) => void;
	/** Asks before deleting the selected instances. */
	onDelete: () => void;
	collapsed: boolean;
	onCollapsedChange: (collapsed: boolean) => void;
	/** Hands over how to undo and redo what was written. */
	onWritten: (step: HistoryStep) => void;
}

/** A property every loaded instance has, with the values they hold and who may change it. */
interface SharedField {
	name: string;
	property: MetadataProperty;
	values: Set<string>;
	/** Instances on which it may be written. */
	writable: string[];
}

/** Kinds of values picked from a structure of their own, edited one instance at a time. */
const STRUCTURED = new Set(['PropertySuperEnum', 'PropertyTree']);

const queryKeyOf = (useCaseId: string, ids: readonly string[]) => ['stillEditTogether', useCaseId, ids];

/**
 * The selected instances in the graph's panel, edited together: the properties they share, with
 * "Mixed" where their values differ. Only the fields changed here are written, to every selected
 * instance that may take them; written at once, as one step to undo.
 */
export function StillEditPanel({
	useCaseId,
	instances,
	onClose,
	onNarrow,
	onDelete,
	collapsed,
	onCollapsedChange,
	onWritten,
}: Readonly<StillEditPanelProps>) {
	const queryClient = useQueryClient();
	const loaded = useMemo(() => instances.slice(0, MAX_BATCH), [instances]);
	const ids = useMemo(() => loaded.flatMap(instance => (instance.id ? [instance.id] : [])), [loaded]);
	const { data: metadata, isLoading, isError } = useQuery({
		queryKey: queryKeyOf(useCaseId, ids),
		queryFn: () => loadMetadata(useCaseId, ids),
		staleTime: 0,
		gcTime: 0,
	});
	const [changes, setChanges] = useState<Record<string, string>>({});
	const [saving, setSaving] = useState(false);

	const byClass = useMemo(() => {
		const found = new Map<string, { name: string; ids: string[] }>();
		instances.forEach(instance => {
			if (!instance.id) return;
			const key = instance.classificationId ?? instance.classificationName ?? '';
			const entry = found.get(key) ?? { name: instance.classificationName || 'Unclassified', ids: [] };
			entry.ids.push(instance.id);
			found.set(key, entry);
		});
		return [...found.values()].sort((a, b) => b.ids.length - a.ids.length);
	}, [instances]);

	const fields = useMemo((): SharedField[] => {
		if (!metadata?.length) return [];
		const byId = new Map(loaded.map(instance => [instance.id, instance]));
		const shared = new Map<string, SharedField>();
		metadata[0].properties?.forEach(property => {
			if (property.name) shared.set(property.name, { name: property.name, property, values: new Set(), writable: [] });
		});
		metadata.forEach(entry => {
			const own = new Map((entry.properties ?? []).map(property => [property.name ?? '', property]));
			shared.forEach((field, name) => {
				const property = own.get(name);
				if (!property) {
					shared.delete(name);
					return;
				}
				field.values.add(property.value ?? '');
				if (entry.id && hasWriteAccess(byId.get(entry.id)) && !property.isReadOnly) field.writable.push(entry.id);
			});
		});
		return [...shared.values()];
	}, [metadata, loaded]);

	/** The fields as the property editor shows them: locked where no selected instance may take a value. */
	const editorProperties = useMemo(
		() =>
			fields.map(field => ({
				...field.property,
				isReadOnly: field.writable.length === 0 || STRUCTURED.has(field.property.propertyType ?? ''),
			})),
		[fields],
	);
	const stored = useMemo(
		() => Object.fromEntries(fields.map(field => [field.name, field.values.size > 1 ? '' : ([...field.values][0] ?? '')])),
		[fields],
	);
	const mixed = useMemo(
		() => new Map(fields.filter(field => field.values.size > 1).map(field => [field.name, !field.values.has('')])),
		[fields],
	);
	const currentValues = useMemo(() => ({ ...stored, ...changes }), [stored, changes]);
	const pending = useMemo(() => new Set(Object.keys(changes)), [changes]);
	const partlyWritable = fields.some(field => field.writable.length > 0 && field.writable.length < (metadata?.length ?? 0));

	/** The property editor reports its whole map; the field that changed is the one that differs from what it showed. */
	const change = (next: Record<string, unknown>) =>
		setChanges(current => {
			const updated = { ...current };
			Object.entries(next).forEach(([name, value]) => {
				const text = normalizeEditValue(value);
				if (text === normalizeEditValue(currentValues[name])) return;
				if (!mixed.has(name) && text === stored[name]) delete updated[name];
				else updated[name] = text;
			});
			return updated;
		});

	const changedCount = pending.size;

	const apply = async () => {
		const written: FieldValues = new Map();
		fields.forEach(field => {
			if (!(field.name in changes)) return;
			field.writable.forEach(id => written.set(id, { ...written.get(id), [field.name]: changes[field.name] }));
		});
		if (written.size === 0) return;
		setSaving(true);
		let result: Awaited<ReturnType<typeof writeFields>>;
		try {
			result = await writeFields(queryClient, useCaseId, written);
		} catch {
			setSaving(false);
			notify({ severity: 'error', title: 'The instances could not be loaded' });
			return;
		}
		const { previous, failed } = result;
		// The values shown are read again with the change notification, once the event router applied them.
		setSaving(false);
		setChanges({});
		if (failed.length > 0)
			notify({ severity: 'error', title: `${failed.length} of ${written.size} instances could not be saved` });
		else
			notify({
				severity: 'info',
				title: `${changedCount === 1 ? '1 property' : `${changedCount} properties`} saved on ${written.size.toLocaleString()} instances, being applied`,
			});
		const succeeded: FieldValues = new Map([...written].filter(([id]) => previous.has(id)));
		if (previous.size > 0) onWritten(fieldsStep(queryClient, useCaseId, previous, succeeded));
	};

	const title =
		byClass.length === 1
			? `${instances.length.toLocaleString()} × ${byClass[0].name}`
			: `${instances.length.toLocaleString()} instances`;

	return (
		<WorkspacePanel
			title={title}
			subtitle="Edited together: the properties they all have"
			onClose={onClose}
			collapsed={collapsed}
			onCollapsedChange={onCollapsedChange}
			scrolls={false}
			footer={
				<Box sx={{ display: 'flex', alignItems: 'center', gap: 1, px: 2, py: 1 }}>
					<Button size="small" color="error" startIcon={<DeleteOutlinedIcon />} onClick={onDelete} disabled={saving}>
						Delete
					</Button>
					<Box sx={{ ml: 'auto', display: 'flex', alignItems: 'center', gap: 1 }}>
						{changedCount > 0 && (
							<Button size="small" startIcon={<UndoOutlinedIcon />} onClick={() => setChanges({})} disabled={saving}>
								Reset
							</Button>
						)}
						<Button size="small" variant="contained" disabled={changedCount === 0 || saving} onClick={() => void apply()}>
							{saving ? 'Saving…' : changedCount > 0 ? `Apply ${changedCount}` : 'Apply'}
						</Button>
					</Box>
				</Box>
			}
		>
			<Box sx={{ minHeight: 0, flex: 1, display: 'flex', flexDirection: 'column', px: 2, pt: 1.5, pb: 1, gap: 1 }}>
				{byClass.length > 1 && (
					<Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 0.5, flexShrink: 0 }}>
						{byClass.map(entry => (
							<Tooltip key={entry.name} title="Select only these">
								<Chip
									size="small"
									variant="outlined"
									label={`${entry.name} ${entry.ids.length.toLocaleString()}`}
									onClick={() => onNarrow(entry.ids)}
								/>
							</Tooltip>
						))}
					</Box>
				)}
				{instances.length > MAX_BATCH && (
					<Alert severity="warning" sx={{ flexShrink: 0, py: 0 }}>
						Only the first {MAX_BATCH} of {instances.length.toLocaleString()} are loaded and changed. Select fewer to change them all.
					</Alert>
				)}
				{partlyWritable && (
					<Typography variant="caption" color="text.secondary" sx={{ flexShrink: 0 }}>
						Some properties may be changed on only part of the selection; they are written where allowed.
					</Typography>
				)}
				{isLoading && <LinearProgress sx={{ borderRadius: 1 }} />}
				{isError && (
					<Typography variant="body2" color="error" sx={{ py: 2, textAlign: 'center' }}>
						The instances could not be loaded.
					</Typography>
				)}
				{!isLoading && !isError && fields.length === 0 && (
					<Typography variant="body2" color="text.secondary" sx={{ py: 2, textAlign: 'center' }}>
						These instances have no property in common.
					</Typography>
				)}
				{fields.length > 0 && (
					<Box sx={{ minHeight: 0, flex: 1, display: 'flex', flexDirection: 'column' }}>
						<GuidelinePropertyEditor
							classificationId=""
							useCaseId={useCaseId}
							currentValues={currentValues}
							onPropertiesChange={change}
							metadataProperties={editorProperties}
							pendingProperties={pending}
							mixedProperties={mixed}
						/>
					</Box>
				)}
			</Box>
		</WorkspacePanel>
	);
}
