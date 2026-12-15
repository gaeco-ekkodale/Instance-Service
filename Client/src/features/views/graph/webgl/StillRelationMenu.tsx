// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Typography } from '@mui/material';
import AddIcon from '@mui/icons-material/Add';
import {
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
} from '../../../../services/instance';
import { truncateUri } from '../utils/nodeStyle';
import { StillMenu } from './StillMenu';

interface StillRelationMenuProps {
	/** Where the line was clicked, in pixels of the graph. */
	point: { x: number; y: number };
	/** The instances the line joins, in the order their names are shown. */
	first: Instance;
	second: Instance;
	/** The relations between the two, either way round. */
	relations: readonly InstanceRelation[];
	/** Whether the user may remove and add relations between the two. */
	mayChange: boolean;
	onRemove: (relation: InstanceRelation) => void;
	/** Offers the relations the ontology allows between the two. */
	onAdd: () => void;
	onClose: () => void;
}

const nameOf = (instance: Instance) => instance.name || instance.classificationName || 'Unnamed';

/** The relations a clicked line stands for, each to be removed on its own, and a way to add another. */
export function StillRelationMenu({ point, first, second, relations, mayChange, onRemove, onAdd, onClose }: Readonly<StillRelationMenuProps>) {
	return (
		<StillMenu
			point={point}
			title={relations.length === 1 ? '1 relation' : `${relations.length} relations`}
			header={
				<>
					<Typography variant="body2" noWrap title={nameOf(first)} sx={{ fontWeight: 600 }}>
						{nameOf(first)}
					</Typography>
					<Typography variant="body2" noWrap title={nameOf(second)} sx={{ fontWeight: 600 }}>
						{nameOf(second)}
					</Typography>
				</>
			}
			sections={[
				{
					items: relations.map(relation => {
						const forward = relation.subjectId === first.id;
						return {
							key: `${relation.subjectId}|${relation.predicateUri}|${relation.objectId}`,
							label: `${forward ? '↓' : '↑'} ${relation.label ?? truncateUri(relation.predicateUri)}`,
							action: mayChange ? { label: 'Remove', onClick: () => onRemove(relation) } : undefined,
						};
					}),
				},
				{
					items: mayChange
						? [{ key: 'add', label: 'Add another relation between them', icon: <AddIcon fontSize="small" />, onSelect: onAdd }]
						: [],
				},
			]}
			footer={
				!mayChange && (
					<Typography variant="caption" color="text.secondary" component="div" sx={{ px: 1.5, py: 1 }}>
						You may not change relations between these two.
					</Typography>
				)
			}
			width={320}
			onClose={onClose}
		/>
	);
}
