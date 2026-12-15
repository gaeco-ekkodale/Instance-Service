// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useEffect, useMemo, useState } from 'react';
import {
	Alert,
	Box,
	Button,
	Chip,
	Dialog,
	DialogActions,
	DialogContent,
	DialogContentText,
	DialogTitle,
	LinearProgress,
	Tab,
	Tabs,
	Typography,
} from '@mui/material';
import DeleteOutlinedIcon from '@mui/icons-material/DeleteOutlined';
import { useQueryClient } from '@tanstack/react-query';
import { useGetNeighbourhood } from '../../hooks';
import {
	ApiError,
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
} from '../../services/instance';
import { useGraphChangeNotifications } from '../../services/signalR/useGraphChangeNotifications';
import { canCreateRelationBetween } from '../../utils/relationRights';
import { apiErrorMessage } from '../../utils/apiErrorMessage';
import { useApplyingInstanceIds } from '../graphWrites/graphWrites';
import { createRelationTracked, deleteInstanceTracked, deleteRelationTracked } from '../graphWrites/trackedWrites';
import { useHost } from '../host/hostContext';
import GuidelinePropertyEditor from '../instanceEditor/GuidelinePropertyEditor';
import { InstanceNameInputField } from '../instanceEditor/components/InstanceNameInputField';
import { InstanceRelationList } from '../instanceEditor/components/InstanceRelationList';
import { groupRelations, relationKeyOf } from '../instanceEditor/components/relationGroups';
import { useInstanceFields } from '../instanceEditor/useInstanceEditor';
import { pendingSx } from '../instances/pendingSx';
import { createEditsStore, INSTANCE_NAME_FIELD, loadedVersion, useInstanceEdits } from '../instances/useInstanceEdits';
import { notify } from '../progress/progressBoard';
import { PendingChangesControls } from '../shell/PendingChanges';
import { truncateUri } from '../views/graph/utils/nodeStyle';

const without = (set: ReadonlySet<string>, key: string) => new Set([...set].filter(entry => entry !== key));

/**
 * The unsaved edits and the names of the instances they belong to, kept in the module: the host
 * unmounts the viewer when it closes its bar, for example while nothing is selected.
 */
const viewerEdits = createEditsStore();
const seenNames = new Map<string, string>();

/**
 * The selected instance in the host's viewer bar: its name and properties, edited in a buffer of
 * the viewer's own and written with its Save, and the instances it is related to. The buffer is
 * kept per instance and outlives the viewer, so edits survive selecting another one and the bar
 * closing; Save writes all of them. Follows the host's selection, and the use case it names once
 * nothing of another one is unsaved.
 */
export function InstancePropertiesViewer() {
	const queryClient = useQueryClient();
	const { selection, select } = useHost();

	const wantedUseCaseId = selection?.useCaseId ?? null;
	const [useCaseId, setUseCaseId] = useState<string | null>(() => {
		const kept = viewerEdits.state();
		return Object.keys(kept.pending).length > 0 && kept.useCaseId ? kept.useCaseId : wantedUseCaseId;
	});
	const edits = useInstanceEdits(useCaseId, viewerEdits);
	// Follows the use case of the selection unless edits in the one shown are unsaved; a selection
	// without a use case is looked for in the one shown last.
	if (wantedUseCaseId && wantedUseCaseId !== useCaseId && edits.pendingCount === 0 && !edits.isSaving) setUseCaseId(wantedUseCaseId);
	const heldBack = !!wantedUseCaseId && wantedUseCaseId !== useCaseId;
	const instanceId = heldBack ? null : (selection?.nodeId ?? null);

	useGraphChangeNotifications(useCaseId);

	const dirty = edits.pendingCount > 0;
	useEffect(() => {
		if (!dirty) return;
		const warn = (event: BeforeUnloadEvent) => event.preventDefault();
		window.addEventListener('beforeunload', warn);
		return () => window.removeEventListener('beforeunload', warn);
	}, [dirty]);

	const { data: neighbourhood, error: neighbourhoodError } = useGetNeighbourhood(useCaseId, instanceId);
	const byId = useMemo(
		() => new Map((neighbourhood?.instances ?? []).flatMap(instance => (instance.id ? [[instance.id, instance] as const] : []))),
		[neighbourhood],
	);
	const access = instanceId ? byId.get(instanceId) : undefined;
	const editor = useInstanceFields(instanceId, useCaseId, edits, access);
	const isApplying = useApplyingInstanceIds().has(instanceId ?? '');

	// The names of the instances seen here, for the list of unsaved changes, which outlives the selection.
	byId.forEach((instance, id) => instance.name && seenNames.set(id, instance.name));

	const [tab, setTab] = useState<'properties' | 'relations'>('properties');
	const [confirmDelete, setConfirmDelete] = useState(false);
	const [removing, setRemoving] = useState<ReadonlySet<string>>(new Set());

	const groups = useMemo(
		() => (instanceId ? groupRelations(instanceId, neighbourhood?.relations ?? [], byId) : []),
		[instanceId, neighbourhood, byId],
	);
	const relationCount = groups.reduce((sum, group) => sum + group.entries.length, 0);
	const neighbourCount = neighbourhood?.neighbourCount ?? 0;

	const show = (instance: Instance) => {
		if (!instance.id || !useCaseId) return;
		select({ nodeId: instance.id, classification: instance.classificationId ?? undefined, useCaseId });
	};

	const nameOf = (id: string) => byId.get(id)?.name || seenNames.get(id) || 'Unnamed';

	const restoreRelation = async ({ subjectId, objectId, predicateUri }: { subjectId: string; objectId: string; predicateUri: string }) => {
		if (!useCaseId) return;
		try {
			await createRelationTracked(useCaseId, { subjectId, objectId, predicateUri, subjectVersion: loadedVersion(queryClient, subjectId) });
		} catch {
			notify({ severity: 'error', title: 'The relation could not be restored' });
		}
	};

	/** Removes a relation; it stays listed, faded, until the event router applied the removal. */
	const removeRelation = async (relation: InstanceRelation) => {
		const { subjectId, objectId, predicateUri } = relation;
		if (!useCaseId || !subjectId || !objectId || !predicateUri) return;
		const key = relationKeyOf(relation);
		const label = relation.label ?? truncateUri(predicateUri);
		setRemoving(current => new Set(current).add(key));
		try {
			const response = await deleteRelationTracked(useCaseId, { subjectId, objectId, predicateUri }, loadedVersion(queryClient, subjectId), {
				onSettled: () => setRemoving(current => without(current, key)),
			});
			// Nothing recorded, so nothing to wait for.
			if ((response.eventIds?.length ?? 0) === 0) setRemoving(current => without(current, key));
			notify({
				severity: 'success',
				title: `Removed: ${nameOf(subjectId)} ${label} ${nameOf(objectId)}`,
				action: { label: 'Undo', onClick: () => void restoreRelation({ subjectId, objectId, predicateUri }) },
				// Time to reach the button: a notice does not pause while hovered.
				closeAfterMs: 8000,
			});
		} catch {
			setRemoving(current => without(current, key));
			notify({ severity: 'error', title: 'The relation could not be removed' });
		}
	};

	const deleteInstance = async () => {
		setConfirmDelete(false);
		if (!useCaseId || !instanceId) return;
		try {
			await deleteInstanceTracked(useCaseId, instanceId);
			// A later save must not try to write its buffered values.
			edits.discardInstance(instanceId);
			select(null);
		} catch (error) {
			notify({ severity: 'error', title: apiErrorMessage(error, 'The instance could not be deleted') });
		}
	};

	const footer = (
		<Box sx={{ display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 1, px: 2, py: 1, borderTop: 1, borderColor: 'divider' }}>
			{instanceId && editor.deleteRight && (
				<Button size="small" color="error" startIcon={<DeleteOutlinedIcon />} onClick={() => setConfirmDelete(true)}>
					Delete
				</Button>
			)}
			<Box sx={{ ml: 'auto', display: 'flex', alignItems: 'center', gap: 1 }}>
				{isApplying && <Chip label="Being applied" size="small" variant="outlined" />}
				<PendingChangesControls
					edits={edits}
					nameOf={id => seenNames.get(id)}
					onShowInstance={id => {
						if (useCaseId) select({ nodeId: id, useCaseId });
					}}
				/>
			</Box>
		</Box>
	);

	const notFound = neighbourhoodError instanceof ApiError && neighbourhoodError.status === 404;

	return (
		<Box sx={{ height: '100%', minHeight: 0, display: 'flex', flexDirection: 'column', bgcolor: 'background.paper' }}>
			{heldBack && (
				<Alert severity="warning" sx={{ m: 1.5, mb: 0 }}>
					The selection is in another use case. Save or discard the unsaved changes below to show it.
				</Alert>
			)}

			{!instanceId ? (
				<Box sx={{ flex: 1, display: 'flex', alignItems: 'center', justifyContent: 'center', p: 3 }}>
					<Typography variant="body2" color="text.secondary" align="center">
						{!heldBack && 'Select an instance to see and edit its properties.'}
					</Typography>
				</Box>
			) : notFound || (neighbourhoodError && !neighbourhood) ? (
				<Box sx={{ flex: 1, display: 'flex', alignItems: 'center', justifyContent: 'center', p: 3 }}>
					<Typography variant="body2" color="text.secondary" align="center">
						{notFound ? 'This instance is not part of the use case, or you may not read it.' : 'The instance could not be loaded.'}
					</Typography>
				</Box>
			) : (
				<>
					<Box sx={{ px: 2, pt: 1.5, pb: 1, flexShrink: 0 }}>
						<Typography variant="subtitle1" noWrap sx={{ fontWeight: 700, lineHeight: 1.3 }}>
							{editor.shownName || access?.name || 'Unnamed'}
						</Typography>
						<Typography variant="caption" color="text.secondary" component="div" noWrap>
							{[access?.classificationName ?? editor.node?.classificationName, access?.guidelineName].filter(Boolean).join(' · ') || ' '}
						</Typography>
					</Box>

					<Tabs
						value={tab}
						onChange={(_, next: 'properties' | 'relations') => setTab(next)}
						variant="fullWidth"
						sx={{ flexShrink: 0, minHeight: 40, borderBottom: 1, borderColor: 'divider', '& .MuiTab-root': { minHeight: 40, textTransform: 'none' } }}
					>
						<Tab value="properties" label="Properties" />
						<Tab value="relations" label={`Relations ${relationCount.toLocaleString()}`} />
					</Tabs>

					{tab === 'properties' ? (
						<Box sx={{ minHeight: 0, flex: 1, display: 'flex', flexDirection: 'column', px: 2, pt: 0.5, pb: 1, overflowY: 'auto' }}>
							{/* Locked while loading: without the stored name, typing here could not be told apart
							    from an edit and would be buffered as one. */}
							<Box sx={{ flexShrink: 0, ...(INSTANCE_NAME_FIELD in editor.bufferedFields && pendingSx) }}>
								<InstanceNameInputField
									label="Name"
									value={editor.shownName}
									isReadonly={!editor.writeRight || editor.isLoading}
									onChange={name => editor.bufferField(INSTANCE_NAME_FIELD, name)}
								/>
							</Box>
							{(editor.isLoading || !neighbourhood) && <LinearProgress sx={{ mt: 1, borderRadius: 1 }} />}
							{!editor.isLoading && editor.node?.properties && useCaseId && (
								<Box sx={{ minHeight: 0, flex: 1, display: 'flex', flexDirection: 'column', pt: 1 }}>
									<GuidelinePropertyEditor
										key={instanceId}
										classificationId={encodeURIComponent(editor.node.classificationId ?? '')}
										useCaseId={useCaseId}
										currentValues={editor.shownProperties}
										onPropertiesChange={editor.bufferProperties}
										metadataProperties={editor.editorProperties}
										pendingProperties={editor.pendingFields}
									/>
								</Box>
							)}
						</Box>
					) : (
						<Box sx={{ minHeight: 0, flex: 1, display: 'flex', flexDirection: 'column' }}>
							{neighbourCount > byId.size - 1 && (
								<Typography variant="caption" color="text.secondary" sx={{ px: 2, pt: 1 }}>
									{(byId.size - 1).toLocaleString()} of {neighbourCount.toLocaleString()} related instances shown, by name.
								</Typography>
							)}
							<InstanceRelationList
								key={instanceId}
								groups={groups}
								onShow={show}
								onRemove={relation => void removeRelation(relation)}
								mayRemove={other => canCreateRelationBetween(access, other)}
								removing={removing}
							/>
						</Box>
					)}
				</>
			)}

			{footer}

			<Dialog open={confirmDelete} onClose={() => setConfirmDelete(false)}>
				<DialogTitle>Delete this instance?</DialogTitle>
				<DialogContent>
					<DialogContentText>
						It is deleted with its relations. If another source, e.g. an import, still delivers it, it stays and can only be deleted
						there.
					</DialogContentText>
				</DialogContent>
				<DialogActions>
					<Button onClick={() => setConfirmDelete(false)}>Cancel</Button>
					<Button color="error" variant="contained" onClick={() => void deleteInstance()}>
						Delete
					</Button>
				</DialogActions>
			</Dialog>
		</Box>
	);
}
