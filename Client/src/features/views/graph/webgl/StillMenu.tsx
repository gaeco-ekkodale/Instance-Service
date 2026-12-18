// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Fragment, ReactNode, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import {
	Box,
	Button,
	Divider,
	InputAdornment,
	List,
	ListItem,
	ListItemButton,
	ListItemIcon,
	ListItemText,
	ListSubheader,
	Paper,
	TextField,
	Typography,
} from '@mui/material';
import CheckIcon from '@mui/icons-material/Check';
import SearchIcon from '@mui/icons-material/Search';

/** A line of a menu. */
export interface StillMenuItem {
	key: string;
	label: string;
	secondary?: string;
	/** A dot in the colours the graph draws it in. */
	swatch?: { fill: string; border: string };
	icon?: ReactNode;
	/** Right-aligned: a count, or the key that does the same. */
	meta?: string;
	/** Marks the chosen one of a choice. */
	checked?: boolean;
	disabled?: boolean;
	danger?: boolean;
	onSelect?: () => void;
	/** A button at the end of the line, for what is done to the line rather than chosen with it. */
	action?: { label: string; onClick: () => void };
}

export interface StillMenuSection {
	title?: string;
	items: readonly StillMenuItem[];
}

interface StillMenuProps {
	/** Where it opens, in pixels of the graph; it is kept inside. */
	point: { x: number; y: number };
	/** Small, above everything else. */
	title?: string;
	/** Below the title, such as the instances the menu is about. */
	header?: ReactNode;
	sections: readonly StillMenuSection[];
	/** Offers a search that filters the lines by what they say. */
	searchPlaceholder?: string;
	/** Takes the search over: the lines are then what the caller found for it, not filtered here. */
	onSearch?: (query: string) => void;
	/** Said when nothing is listed. */
	empty?: string;
	footer?: ReactNode;
	width?: number;
	/** The button that opened it; a press on it is left to the button, which closes the menu. */
	anchor?: Element | null;
	/**
	 * The line chosen with the arrow keys, for a menu whose keys come from a field outside it, as
	 * the search in the header; the menu then leaves the focus where it is.
	 */
	active?: number;
	onActiveChange?: (active: number) => void;
	onClose: () => void;
}

/**
 * The one kind of menu of the graph: what to add, an instance, a line, the relations to choose,
 * grouping, colour and size. The same look, the same search, the same keys: type to search, the
 * arrow keys to move, Enter to choose, Esc to close; a click anywhere else closes it too.
 */
export function StillMenu({
	point,
	title,
	header,
	sections,
	searchPlaceholder,
	onSearch,
	empty,
	footer,
	width = 300,
	anchor,
	active: activeFromOutside,
	onActiveChange,
	onClose,
}: Readonly<StillMenuProps>) {
	const ref = useRef<HTMLDivElement>(null);
	const [at, setAt] = useState(point);
	const [query, setQuery] = useState('');
	const [ownActive, setOwnActive] = useState(0);
	const steered = activeFromOutside !== undefined;
	const active = steered ? activeFromOutside : ownActive;
	const setActive = (next: number | ((current: number) => number)) => {
		const value = typeof next === 'function' ? next(active) : next;
		if (steered) onActiveChange?.(value);
		else setOwnActive(value);
	};

	const shown = useMemo(() => {
		const needle = query.trim().toLowerCase();
		if (!needle || onSearch) return sections.filter(section => section.items.length > 0);
		return sections
			.map(section => ({
				...section,
				items: section.items.filter(item =>
					[item.label, item.secondary, section.title].some(text => (text ?? '').toLowerCase().includes(needle)),
				),
			}))
			.filter(section => section.items.length > 0);
	}, [sections, query, onSearch]);
	const choosable = useMemo(() => shown.flatMap(section => section.items.filter(item => item.onSelect && !item.disabled)), [shown]);
	if (!steered && ownActive >= choosable.length && ownActive > 0) setOwnActive(0);

	useLayoutEffect(() => {
		const element = ref.current;
		const parent = element?.parentElement;
		if (!element || !parent) return;
		setAt({
			x: Math.max(8, Math.min(point.x, parent.clientWidth - element.offsetWidth - 8)),
			y: Math.max(8, Math.min(point.y, parent.clientHeight - element.offsetHeight - 8)),
		});
	}, [point]);
	useEffect(() => {
		const element = ref.current;
		if (!searchPlaceholder && !steered) element?.focus();
		// A pointer press, not mousedown: a touch on the canvas sends no mousedown.
		const close = (event: PointerEvent) => {
			const target = event.target as Node;
			if (!element?.contains(target) && !anchor?.contains(target)) onClose();
		};
		document.addEventListener('pointerdown', close);
		return () => document.removeEventListener('pointerdown', close);
	}, [onClose, searchPlaceholder, anchor, steered]);
	useEffect(() => {
		ref.current?.querySelector(`[data-choice="${active}"]`)?.scrollIntoView({ block: 'nearest' });
	}, [active]);

	let choice = -1;
	return (
		<Paper
			ref={ref}
			tabIndex={-1}
			elevation={10}
			role="menu"
			aria-label={title}
			data-workspace-panel
			onKeyDown={event => {
				event.stopPropagation();
				if (event.key === 'Escape') onClose();
				else if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
					event.preventDefault();
					if (choosable.length > 0) setActive(current => (current + (event.key === 'ArrowDown' ? 1 : choosable.length - 1)) % choosable.length);
				} else if (event.key === 'Enter' && choosable[active]) {
					event.preventDefault();
					choosable[active].onSelect?.();
				}
			}}
			sx={{
				position: 'absolute',
				left: at.x,
				top: at.y,
				zIndex: 40,
				width,
				maxWidth: 'calc(100% - 16px)',
				borderRadius: '10px',
				overflow: 'hidden',
				outline: 'none',
				display: 'flex',
				flexDirection: 'column',
			}}
		>
			{(title || header || searchPlaceholder) && (
				<Box sx={{ px: 1.5, pt: 0.75, pb: searchPlaceholder || header ? 1 : 0.25 }}>
					{title && (
						<Typography variant="overline" sx={{ lineHeight: 2, display: 'block', fontSize: '0.6rem', color: 'text.disabled' }}>
							{title}
						</Typography>
					)}
					{header}
					{searchPlaceholder && (
						<TextField
							autoFocus
							size="small"
							fullWidth
							placeholder={searchPlaceholder}
							value={query}
							onChange={event => {
								setQuery(event.target.value);
								setActive(0);
								onSearch?.(event.target.value);
							}}
							sx={{ mt: header ? 1 : 0 }}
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
					)}
				</Box>
			)}
			{(title || header || searchPlaceholder) && <Divider />}
			<List dense disablePadding sx={{ maxHeight: 380, overflowY: 'auto', py: 0.5 }}>
				{shown.map((section, at) => (
					<Fragment key={section.title ?? at}>
						{section.title && (
							<ListSubheader sx={{ lineHeight: '28px', fontSize: 11, fontWeight: 700, textTransform: 'uppercase', letterSpacing: 0.4 }}>
								{section.title}
							</ListSubheader>
						)}
						{section.items.map(item => {
							const position = item.onSelect && !item.disabled ? ++choice : -1;
							const content = (
								<>
									{(item.checked !== undefined || item.icon) && (
										<ListItemIcon sx={{ minWidth: 28, color: item.danger ? 'error.main' : undefined }}>
											{item.icon ?? (item.checked ? <CheckIcon fontSize="small" /> : null)}
										</ListItemIcon>
									)}
									{item.swatch && (
										<Box
											component="span"
											sx={{
												width: 12,
												height: 12,
												flex: 'none',
												mr: 1.25,
												borderRadius: '50%',
												bgcolor: item.swatch.fill,
												border: `2px solid ${item.swatch.border}`,
											}}
										/>
									)}
									<ListItemText
										primary={item.label}
										secondary={item.secondary}
										slotProps={{
											primary: { noWrap: true, title: item.label, sx: { fontSize: 14, color: item.danger ? 'error.main' : undefined } },
											secondary: { noWrap: true },
										}}
									/>
									{item.meta && (
										<Typography variant="caption" color="text.secondary" sx={{ ml: 1, whiteSpace: 'nowrap' }}>
											{item.meta}
										</Typography>
									)}
									{item.action && (
										<Button
											size="small"
											color="error"
											variant="outlined"
											onClick={event => {
												event.stopPropagation();
												item.action!.onClick();
											}}
											sx={{ ml: 1, minWidth: 0, py: 0, textTransform: 'none', flexShrink: 0 }}
										>
											{item.action.label}
										</Button>
									)}
								</>
							);
							return item.onSelect ? (
								<ListItemButton
									key={item.key}
									data-choice={position}
									selected={position === active && position >= 0}
									disabled={item.disabled}
									onMouseEnter={() => position >= 0 && setActive(position)}
									onClick={item.onSelect}
									sx={{ px: 1.5, py: 0.25 }}
								>
									{content}
								</ListItemButton>
							) : (
								<ListItem key={item.key} sx={{ px: 1.5, py: 0.25, opacity: item.disabled ? 0.5 : 1 }}>
									{content}
								</ListItem>
							);
						})}
					</Fragment>
				))}
				{shown.length === 0 && (
					<Typography variant="body2" color="text.secondary" sx={{ p: 2, textAlign: 'center' }}>
						{query ? `Nothing matches "${query}".` : (empty ?? 'Nothing to choose here.')}
					</Typography>
				)}
			</List>
			{footer && (
				<>
					<Divider />
					{footer}
				</>
			)}
		</Paper>
	);
}
