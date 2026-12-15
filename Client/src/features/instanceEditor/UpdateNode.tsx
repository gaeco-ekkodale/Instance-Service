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
	Box,
	Button,
	Chip,
	Dialog,
	DialogActions,
	DialogContent,
	DialogContentText,
	DialogTitle,
	Divider,
	LinearProgress,
	Skeleton,
} from '@mui/material';
import DeleteOutlinedIcon from '@mui/icons-material/DeleteOutlined';
import UndoOutlinedIcon from '@mui/icons-material/UndoOutlined';
import { useState } from 'react';
import { Route } from '../../routes/instancesRoute';
import GuidelinePropertyEditor from './GuidelinePropertyEditor';
import { createSearchParams, useNavigate } from 'react-router-dom';
import { useDeleteInstance } from './hooks';
import { InstanceNameInputField } from './components/InstanceNameInputField';
import { INSTANCE_NAME_FIELD } from '../instances/useInstanceEdits';
import { useInstanceEditor } from './useInstanceEditor';
import { pendingSx } from '../instances/pendingSx';
import { useApplyingInstanceIds } from '../graphWrites/graphWrites';

interface UpdateNodeProps {
	/** Closes the dialog, both on Close and after deleting. */
	onClose: () => void;
}

function PropertiesSkeleton() {
	return (
		<Box sx={{ px: 1 }}>
			<LinearProgress sx={{ mb: 1.5, borderRadius: 1 }} />
			{[...Array(6)].map((_, i) => (
				<Skeleton key={i} variant="rounded" height={36} sx={{ mb: 0.5 }} />
			))}
		</Box>
	);
}

/**
 * Edits one instance in a dialog, through the page's edit buffer (see useInstanceEditor).
 * Deleting is immediate - it cannot be expressed as a buffered value.
 */
export const UpdateNode = ({ onClose }: UpdateNodeProps) => {
	const navigate = useNavigate();
	const [deleteConfirmOpen, setDeleteConfirmOpen] = useState<boolean>(false);
	const { useCaseId, nodeId, classificationId, textQuery } = Route.useSearch();

	const {
		node,
		isLoading,
		graphInstance,
		bufferedFields,
		pendingFields,
		shownName,
		shownProperties,
		bufferField,
		bufferProperties,
		writeRight,
		deleteRight,
		editorProperties,
		reset,
	} = useInstanceEditor(nodeId, useCaseId);
	const instanceId = nodeId ?? '';
	const isApplying = useApplyingInstanceIds().has(instanceId);
	const hasBufferedFields = Object.keys(bufferedFields).length > 0;

	/** Drops the opened instance from the URL, keeping the filters of the current view. */
	const resetSearch = () => {
		if (!useCaseId) return;

		const params = createSearchParams({
			useCaseId: `${useCaseId}`,
			...(classificationId && { classificationId }),
			...(textQuery && { textQuery }),
		});

		navigate({
			pathname: Route.path,
			search: `?${params.toString()}`,
		});
	};

	const { mutateAsync: deleteNodeHandler } = useDeleteInstance(nodeId, useCaseId);

	const handleDeleteNode = async () => {
		setDeleteConfirmOpen(false);
		await deleteNodeHandler();
		// The instance leaves the views, so a later save must not try to write its buffered values.
		reset();
		onClose();
		resetSearch();
	};

	const encodedClassificationURI = node?.classificationId
		? encodeURIComponent(node.classificationId)
		: '';

	return (
		<Box className="flex flex-col min-h-0 flex-1">
			<Box className="sticky top-0 bg-white z-10 shrink-0">
				<Box sx={{ display: 'flex', gap: 0.5, flexWrap: 'wrap', mb: 1 }}>
					{node?.classificationName && (
						<Chip label={node.classificationName} size="small" color="secondary" />
					)}
					{graphInstance?.guidelineName && (
						<Chip label={graphInstance.guidelineName} size="small" variant="outlined" />
					)}
					{isApplying && <Chip label="Being applied" size="small" variant="outlined" />}
				</Box>
				{/* Locked while loading: without the stored name, typing here could not be
				    told apart from an edit and would be buffered as one. */}
				<Box sx={{ p: 0.5, ...(INSTANCE_NAME_FIELD in bufferedFields && pendingSx) }}>
					<InstanceNameInputField
						label="InstanceName"
						value={shownName}
						isReadonly={!writeRight || isLoading}
						onChange={name => bufferField(INSTANCE_NAME_FIELD, name)}
					/>
				</Box>
				<Divider sx={{ mt: 1.5 }} />
			</Box>

			<Box className="flex-1 min-h-0 overflow-auto" sx={{ pt: 1 }}>
				{isLoading && <PropertiesSkeleton />}

				{!isLoading && node?.properties && (
					<GuidelinePropertyEditor
						key={nodeId}
						classificationId={encodedClassificationURI}
						useCaseId={useCaseId!}
						currentValues={shownProperties}
						onPropertiesChange={bufferProperties}
						metadataProperties={editorProperties}
						pendingProperties={pendingFields}
					/>
				)}
			</Box>

			<Box className="shrink-0 flex items-center gap-2" sx={{ mt: 2 }}>
				{/* Relations are removed individually by right-clicking the connection in the graph. */}
				{deleteRight && (
					<Button
						variant="contained"
						color="error"
						startIcon={<DeleteOutlinedIcon />}
						onClick={() => setDeleteConfirmOpen(true)}
					>
						Delete
					</Button>
				)}
				<Box className="ml-auto flex items-center gap-2">
					{hasBufferedFields && (
						<Button
							variant="outlined"
							startIcon={<UndoOutlinedIcon />}
							onClick={reset}
						>
							Reset
						</Button>
					)}
					<Button variant="contained" color="secondary" onClick={onClose}>
						Close
					</Button>
				</Box>
			</Box>

			<Dialog open={deleteConfirmOpen} onClose={() => setDeleteConfirmOpen(false)}>
				<DialogTitle>Delete instance?</DialogTitle>
				<DialogContent>
					<DialogContentText>
						{node?.name ? `"${node.name}"` : 'This instance'} is deleted with its relations.
						If another source, e.g. an import, still delivers it, it stays and can only be
						deleted there.
					</DialogContentText>
				</DialogContent>
				<DialogActions>
					<Button onClick={() => setDeleteConfirmOpen(false)}>Cancel</Button>
					<Button variant="contained" color="error" onClick={handleDeleteNode}>
						Delete
					</Button>
				</DialogActions>
			</Dialog>
		</Box>
	);
};
