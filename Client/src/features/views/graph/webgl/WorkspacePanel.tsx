// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { ReactNode } from 'react';
import { Box, IconButton, Paper, Tooltip, Typography } from '@mui/material';
import CloseIcon from '@mui/icons-material/Close';
import ExpandLessIcon from '@mui/icons-material/ExpandLess';
import ExpandMoreIcon from '@mui/icons-material/ExpandMore';
import { useIsTourOpen } from '../../../tour/tourOpen';

/** A little off the top edge of the graph, as off the right one. */
const TOP = 16;

/** Keeps the help button free: 40 px high, 24 px off the bottom of the viewport, which the graph reaches. */
const HELP_CLEARANCE = 80;

interface WorkspacePanelProps {
	title: ReactNode;
	subtitle?: ReactNode;
	/** Shown at the bottom, outside the scrolling part, such as the buttons that save. */
	footer?: ReactNode;
	/** Offers a close button and closes on Esc; without it the panel can only be collapsed. */
	onClose?: () => void;
	/** Held by the graph, so that the panel stays collapsed while what it shows changes. */
	collapsed: boolean;
	onCollapsedChange: (collapsed: boolean) => void;
	/** Off for content that scrolls a part of itself and keeps the rest in place. */
	scrolls?: boolean;
	children: ReactNode;
}

/**
 * The panel the graph shows what is selected in, floating in its top right corner. It stays in
 * place, so that it is always found in the same spot, and collapses to its header to free the
 * graph below it. While the help is open in the bottom right corner, the panel is collapsed, as
 * the two would cover each other.
 */
export function WorkspacePanel({
	title,
	subtitle,
	footer,
	onClose,
	collapsed: collapsedByUser,
	onCollapsedChange,
	scrolls = true,
	children,
}: Readonly<WorkspacePanelProps>) {
	const tourOpen = useIsTourOpen();
	const collapsed = collapsedByUser || tourOpen;

	return (
		<Paper
			role="region"
			aria-label={typeof title === 'string' ? title : undefined}
			data-workspace-panel
			elevation={6}
			onKeyDown={event => {
				if (event.key === 'Escape' && onClose) {
					event.stopPropagation();
					onClose();
				}
			}}
			sx={{
				position: 'absolute',
				top: TOP,
				right: 16,
				zIndex: 30,
				// Half of a narrow graph at most, so that the graph stays usable beside it.
				width: 'clamp(300px, 50%, 480px)',
				maxWidth: 'calc(100% - 32px)',
				maxHeight: `calc(100% - ${TOP + HELP_CLEARANCE}px)`,
				display: 'flex',
				flexDirection: 'column',
				overflow: 'hidden',
				borderRadius: '14px',
			}}
		>
			<Box sx={{ display: 'flex', alignItems: 'flex-start', gap: 0.5, px: 2, pt: 1.5, pb: collapsed ? 1.5 : 1, borderBottom: collapsed ? 0 : 1, borderColor: 'divider' }}>
				<Box sx={{ minWidth: 0, flex: 1 }}>
					<Typography variant="subtitle1" noWrap sx={{ fontWeight: 700, lineHeight: 1.3 }}>
						{title}
					</Typography>
					{subtitle && (
						<Typography variant="caption" color="text.secondary" component="div" noWrap>
							{subtitle}
						</Typography>
					)}
				</Box>
				<Tooltip title={collapsed ? 'Expand' : 'Collapse'}>
					{/* Disabled while the help is open, which a tooltip cannot hang on directly. */}
					<span>
						<IconButton
							size="small"
							aria-label={collapsed ? 'Expand the panel' : 'Collapse the panel'}
							aria-expanded={!collapsed}
							disabled={tourOpen}
							onClick={() => onCollapsedChange(!collapsedByUser)}
						>
							{collapsed ? <ExpandMoreIcon fontSize="small" /> : <ExpandLessIcon fontSize="small" />}
						</IconButton>
					</span>
				</Tooltip>
				{onClose && (
					<Tooltip title="Close (Esc)">
						<IconButton size="small" aria-label="Close the panel" onClick={onClose}>
							<CloseIcon fontSize="small" />
						</IconButton>
					</Tooltip>
				)}
			</Box>
			{!collapsed && (
				<>
					<Box
						sx={
							scrolls
								? { minHeight: 0, flex: 1, overflowY: 'auto' }
								: { minHeight: 0, flex: 1, display: 'flex', flexDirection: 'column', overflow: 'hidden' }
						}
					>
						{children}
					</Box>
					{footer && <Box sx={{ borderTop: 1, borderColor: 'divider' }}>{footer}</Box>}
				</>
			)}
		</Paper>
	);
}
