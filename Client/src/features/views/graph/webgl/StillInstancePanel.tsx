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
import { Box, Button, Chip, LinearProgress, Tab, Tabs, Typography } from '@mui/material';
import DeleteOutlinedIcon from '@mui/icons-material/DeleteOutlined';
import UndoOutlinedIcon from '@mui/icons-material/UndoOutlined';
import {
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
} from '../../../../services/instance';
import GuidelinePropertyEditor from '../../../instanceEditor/GuidelinePropertyEditor';
import { InstanceNameInputField } from '../../../instanceEditor/components/InstanceNameInputField';
import { InstanceRelationList } from '../../../instanceEditor/components/InstanceRelationList';
import { groupRelations } from '../../../instanceEditor/components/relationGroups';
import { useInstanceEditor } from '../../../instanceEditor/useInstanceEditor';
import { INSTANCE_NAME_FIELD } from '../../../instances/useInstanceEdits';
import { pendingSx } from '../../../instances/pendingSx';
import { useApplyingInstanceIds } from '../../../graphWrites/graphWrites';
import { canCreateRelationBetween } from '../../../../utils/relationRights';
import { WorkspacePanel } from './WorkspacePanel';

interface StillInstancePanelProps {
	useCaseId: string;
	instance: Instance;
	relations: readonly InstanceRelation[];
	instancesById: ReadonlyMap<string, Instance>;
	collapsed: boolean;
	onCollapsedChange: (collapsed: boolean) => void;
	onClose: () => void;
	/** Selects the instance and brings it into view. */
	onShow: (instanceId: string) => void;
	/** Asks before deleting the instance with its relations. */
	onDelete: () => void;
	/** Removes one relation, as a step to undo. */
	onRemoveRelation: (relation: InstanceRelation) => void;
	/** The other end of the line clicked in the graph, whose relations are marked in the list. */
	markedPartnerId?: string;
}

/**
 * The selected instance in the graph's panel: its properties, edited through the page's edit
 * buffer as in the table, and the instances it is related to.
 */
export function StillInstancePanel({
	useCaseId,
	instance,
	relations,
	instancesById,
	collapsed,
	onCollapsedChange,
	onClose,
	onShow,
	onDelete,
	onRemoveRelation,
	markedPartnerId,
}: Readonly<StillInstancePanelProps>) {
	const [tab, setTab] = useState<'properties' | 'relations'>('properties');
	const instanceId = instance.id ?? '';
	const editor = useInstanceEditor(instanceId, useCaseId);
	const pendingCount = editor.pendingFields.size;
	const isApplying = useApplyingInstanceIds().has(instanceId);

	const groups = useMemo(() => groupRelations(instanceId, relations, instancesById), [relations, instanceId, instancesById]);
	const relationCount = groups.reduce((sum, group) => sum + group.entries.length, 0);

	const subtitle = [instance.classificationName, instance.guidelineName].filter(Boolean).join(' · ');

	return (
		<WorkspacePanel
			title={editor.shownName || 'Unnamed'}
			subtitle={subtitle}
			onClose={onClose}
			collapsed={collapsed}
			onCollapsedChange={onCollapsedChange}
			scrolls={false}
			footer={
				<Box sx={{ display: 'flex', alignItems: 'center', gap: 1, px: 2, py: 1 }}>
					{editor.deleteRight && (
						<Button size="small" color="error" startIcon={<DeleteOutlinedIcon />} onClick={onDelete}>
							Delete
						</Button>
					)}
					<Box sx={{ ml: 'auto', display: 'flex', alignItems: 'center', gap: 1 }}>
						{isApplying && <Chip label="Being applied" size="small" variant="outlined" />}
						{pendingCount > 0 && (
							<>
								<Typography variant="caption" color="text.secondary">
									{pendingCount} not saved yet
								</Typography>
								<Button size="small" startIcon={<UndoOutlinedIcon />} onClick={editor.reset}>
									Reset
								</Button>
							</>
						)}
					</Box>
				</Box>
			}
		>
			<Tabs
				value={tab}
				onChange={(_, next: 'properties' | 'relations') => setTab(next)}
				variant="fullWidth"
				sx={{ minHeight: 40, borderBottom: 1, borderColor: 'divider', '& .MuiTab-root': { minHeight: 40, textTransform: 'none' } }}
			>
				<Tab value="properties" label="Properties" />
				<Tab value="relations" label={`Relations ${relationCount.toLocaleString()}`} />
			</Tabs>

			{tab === 'properties' ? (
				<Box sx={{ minHeight: 0, flex: 1, display: 'flex', flexDirection: 'column', px: 2, pt: 0.5, pb: 1 }}>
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
					{editor.isLoading && <LinearProgress sx={{ mt: 1, borderRadius: 1 }} />}
					{!editor.isLoading && editor.node?.properties && (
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
				<InstanceRelationList
					key={instanceId}
					groups={groups}
					onShow={other => other.id && onShow(other.id)}
					onRemove={onRemoveRelation}
					mayRemove={other => canCreateRelationBetween(instance, other)}
					markedId={markedPartnerId}
				/>
			)}
		</WorkspacePanel>
	);
}
