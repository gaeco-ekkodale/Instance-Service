// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Tooltip } from '@mui/material';
import NearMeOutlinedIcon from '@mui/icons-material/NearMeOutlined';
import PanToolOutlinedIcon from '@mui/icons-material/PanToolOutlined';
import GestureOutlinedIcon from '@mui/icons-material/GestureOutlined';
import AddIcon from '@mui/icons-material/Add';
import UndoOutlinedIcon from '@mui/icons-material/UndoOutlined';
import RedoOutlinedIcon from '@mui/icons-material/RedoOutlined';
import type { ReactNode } from 'react';
import type { StillTool } from './stillGraph';

const TOOLS: { tool: StillTool; key: string; label: string; hint: string; icon: ReactNode }[] = [
	{
		tool: 'create',
		key: 'N',
		label: 'Create',
		hint: 'Click an empty spot for a new instance, click an instance and then another to relate them',
		icon: <AddIcon />,
	},
	{
		tool: 'select',
		key: 'V',
		label: 'Select',
		hint: 'Click to select, Shift-click to add, drag to move, Shift-drag for a lasso',
		// The arrow of a pointer, pointing up and left.
		icon: <NearMeOutlinedIcon fontSize="small" sx={{ transform: 'scaleX(-1)' }} />,
	},
	{ tool: 'pan', key: 'H', label: 'Pan', hint: 'Drag anywhere to move the view', icon: <PanToolOutlinedIcon fontSize="small" /> },
	{ tool: 'lasso', key: 'L', label: 'Lasso', hint: 'Draw round instances to select them', icon: <GestureOutlinedIcon fontSize="small" /> },
];

interface StillToolRailProps {
	tool: StillTool;
	onTool: (tool: StillTool) => void;
	nextUndo?: string;
	nextRedo?: string;
	onUndo: () => void;
	onRedo: () => void;
}

const railButton = (active: boolean, disabled: boolean) =>
	`flex h-9 w-9 items-center justify-center rounded-md ${
		active ? 'bg-primary text-white' : 'text-gray-700 hover:bg-gray-100'
	} ${disabled ? 'cursor-default opacity-40 hover:bg-transparent' : ''}`;

/** Create is what the workspace is for, so it comes first and stands out also while not chosen. */
const createButton = (active: boolean) =>
	`flex h-9 w-9 items-center justify-center rounded-md ${
		active ? 'bg-primary text-white' : 'bg-primary/10 text-primary hover:bg-primary/20'
	}`;

/** The tools of the workspace down the left edge, as on a whiteboard, Create first, with undo and redo below. */
export function StillToolRail({ tool, onTool, nextUndo, nextRedo, onUndo, onRedo }: Readonly<StillToolRailProps>) {
	return (
		<div
			role="toolbar"
			aria-label="Tools"
			aria-orientation="vertical"
			className="absolute left-4 top-1/2 z-20 flex -translate-y-1/2 flex-col gap-1 rounded-lg bg-white p-1 shadow-md"
		>
			{TOOLS.map(entry => [
				entry.tool === 'select' && <div key="apart" className="mx-1.5 my-0.5 border-t border-gray-200" />,
				<Tooltip
					key={entry.tool}
					placement="right"
					title={
						<>
							<div className="font-semibold">
								{entry.label} <span className="font-normal opacity-70">({entry.key})</span>
							</div>
							<div>{entry.hint}</div>
						</>
					}
				>
					<span>
						<button
							aria-label={entry.label}
							aria-pressed={tool === entry.tool}
							onClick={() => onTool(entry.tool)}
							className={entry.tool === 'create' ? createButton(tool === entry.tool) : railButton(tool === entry.tool, false)}
						>
							{entry.icon}
						</button>
					</span>
				</Tooltip>,
			])}
			<div className="mx-1.5 my-0.5 border-t border-gray-200" />
			<Tooltip placement="right" title={nextUndo ? `Undo ${nextUndo.toLowerCase()} (Ctrl+Z)` : 'Nothing to undo'}>
				<span>
					<button aria-label="Undo" disabled={!nextUndo} onClick={onUndo} className={railButton(false, !nextUndo)}>
						<UndoOutlinedIcon fontSize="small" />
					</button>
				</span>
			</Tooltip>
			<Tooltip placement="right" title={nextRedo ? `Redo ${nextRedo.toLowerCase()} (Ctrl+Y)` : 'Nothing to redo'}>
				<span>
					<button aria-label="Redo" disabled={!nextRedo} onClick={onRedo} className={railButton(false, !nextRedo)}>
						<RedoOutlinedIcon fontSize="small" />
					</button>
				</span>
			</Tooltip>
		</div>
	);
}
