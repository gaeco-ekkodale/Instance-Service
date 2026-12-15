// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useState } from 'react';
import {
	Box,
	IconButton,
	InputAdornment,
	List,
	ListItem,
	ListItemButton,
	ListItemText,
	ListSubheader,
	TextField,
	Tooltip,
	Typography,
} from '@mui/material';
import LinkOffIcon from '@mui/icons-material/LinkOff';
import SearchIcon from '@mui/icons-material/Search';
import {
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
} from '../../../services/instance';
import { relationKeyOf, type RelationGroup } from './relationGroups';

/** Rows listed per relation; a storey can hold thousands of spaces, which a search narrows down. */
const ROWS_PER_GROUP = 100;

interface InstanceRelationListProps {
	groups: RelationGroup[];
	onShow: (other: Instance) => void;
	onRemove: (relation: InstanceRelation) => void;
	mayRemove: (other: Instance) => boolean;
	markedId?: string;
	/** Relations removed and not yet gone, shown faded without their remove button. */
	removing?: ReadonlySet<string>;
}

/** The instances one is related to, by direction and relation: each a click away, each relation removable. */
export function InstanceRelationList({ groups, onShow, onRemove, mayRemove, markedId, removing }: Readonly<InstanceRelationListProps>) {
	const [query, setQuery] = useState('');
	const needle = query.trim().toLowerCase();
	const shown = needle
		? groups
				.map(group => ({
					...group,
					entries: group.entries.filter(
						({ other }) =>
							(other.name ?? '').toLowerCase().includes(needle) ||
							(other.classificationName ?? '').toLowerCase().includes(needle),
					),
				}))
				.filter(group => group.entries.length > 0)
		: groups;

	if (groups.length === 0) {
		return (
			<Typography variant="body2" color="text.secondary" sx={{ p: 3, textAlign: 'center' }}>
				This instance is not related to any other.
			</Typography>
		);
	}

	return (
		<Box sx={{ minHeight: 0, flex: 1, display: 'flex', flexDirection: 'column' }}>
			<Box sx={{ px: 2, pt: 1.5, pb: 1, flexShrink: 0 }}>
				<TextField
					size="small"
					fullWidth
					placeholder="Search related instances…"
					value={query}
					onChange={event => setQuery(event.target.value)}
					slotProps={{
						input: {
							startAdornment: (
								<InputAdornment position="start">
									<SearchIcon fontSize="small" color="action" />
								</InputAdornment>
							),
						},
					}}
				/>
			</Box>
			<List dense disablePadding sx={{ minHeight: 0, flex: 1, overflowY: 'auto', pb: 1 }}>
				{shown.map(group => (
					<li key={group.key}>
						<ul style={{ padding: 0 }}>
							<ListSubheader sx={{ lineHeight: '32px', fontSize: 12, fontWeight: 600, display: 'flex', gap: 1 }}>
								<span style={{ flex: 1, minWidth: 0, overflow: 'hidden', textOverflow: 'ellipsis' }}>{group.title}</span>
								<span>{group.entries.length.toLocaleString()}</span>
							</ListSubheader>
							{group.entries.slice(0, ROWS_PER_GROUP).map(({ other, relation }) => {
								const isRemoving = !!removing?.has(relationKeyOf(relation));
								return (
									<ListItem
										key={other.id}
										disablePadding
										sx={isRemoving ? { opacity: 0.5 } : undefined}
										secondaryAction={
											!isRemoving &&
											mayRemove(other) && (
												<Tooltip title="Remove this relation">
													<IconButton
														edge="end"
														size="small"
														aria-label={`Remove the relation to ${other.name || 'Unnamed'}`}
														onClick={() => onRemove(relation)}
													>
														<LinkOffIcon fontSize="small" />
													</IconButton>
												</Tooltip>
											)
										}
									>
										<ListItemButton selected={other.id === markedId} onClick={() => onShow(other)} sx={{ px: 2 }}>
											<ListItemText
												primary={other.name || 'Unnamed'}
												secondary={isRemoving ? 'Being removed' : other.classificationName}
												slotProps={{ primary: { noWrap: true }, secondary: { noWrap: true } }}
											/>
										</ListItemButton>
									</ListItem>
								);
							})}
							{group.entries.length > ROWS_PER_GROUP && (
								<Typography variant="caption" color="text.secondary" component="div" sx={{ px: 2, py: 0.5 }}>
									{(group.entries.length - ROWS_PER_GROUP).toLocaleString()} more; search to find them.
								</Typography>
							)}
						</ul>
					</li>
				))}
				{shown.length === 0 && (
					<Typography variant="body2" color="text.secondary" sx={{ p: 2, textAlign: 'center' }}>
						No related instance matches "{query}".
					</Typography>
				)}
			</List>
		</Box>
	);
}
