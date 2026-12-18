// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useCallback, useDeferredValue, useEffect, useMemo, useRef, useState } from 'react';
import { createPortal } from 'react-dom';
import { useMutation, useQueryClient } from '@tanstack/react-query';
import { notify } from '../../../progress/progressBoard';
import {
	Box,
	Button,
	Divider,
	Dialog,
	DialogActions,
	DialogContent,
	DialogContentText,
	DialogTitle,
	IconButton,
	InputBase,
	Paper,
	Tooltip,
	Typography,
} from '@mui/material';
import AddIcon from '@mui/icons-material/Add';
import FilterListIcon from '@mui/icons-material/FilterList';
import AccountTreeOutlinedIcon from '@mui/icons-material/AccountTreeOutlined';
import PaletteOutlinedIcon from '@mui/icons-material/PaletteOutlined';
import FitScreenIcon from '@mui/icons-material/FitScreen';
import BubbleChartOutlinedIcon from '@mui/icons-material/BubbleChartOutlined';
import RemoveIcon from '@mui/icons-material/Remove';
import ArrowDropDownIcon from '@mui/icons-material/ArrowDropDown';
import DeleteOutlinedIcon from '@mui/icons-material/DeleteOutlined';
import EditOutlinedIcon from '@mui/icons-material/EditOutlined';
import HubOutlinedIcon from '@mui/icons-material/HubOutlined';
import LinkIcon from '@mui/icons-material/Link';
import SearchIcon from '@mui/icons-material/Search';
import {
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
	InstanceService_Api_Dto_Ontology_RelationDTO as OntologyRelation,
	InstanceService_Api_Dto_Request_CreateRelation as CreateRelation,
	InstanceService_Api_Dto_Request_CreateInstance_CreateInstanceWithRelation as CreateWithRelation,
	InstanceService_Domain_Models_Enums_Direction as Direction,
	InstancesService,
	InstanceService_Domain_Models_Enums_Accessibility as Accessibility,
	InstanceService_Domain_Models_Enums_Placement as Placement,
} from '../../../../services/instance';
import { onPositionsChanged, PositionsChanged } from '../../../../services/signalR/positionChanges';
import { useGetClassifications, useLatestRef } from '../../../../hooks';
import { canCreateRelationBetween, hasWriteAccess, isAccessible } from '../../../../utils/relationRights';
import { useInstances } from '../../../instances/instancesContext';
import { useHostEditsProperties } from '../../../host/hostContext';
import { useHeaderSlot } from '../../../shell/headerSlotContext';
import { INSTANCE_NAME_FIELD } from '../../../instances/useInstanceEdits';
import { createRelationKey, forgetRelationCreate, useCreateInstance } from '../../../instanceEditor/hooks';
import { createRelationTracked, deleteInstancesTracked } from '../../../graphWrites/trackedWrites';
import { accessBorderColor, accessFillColor, truncateUri } from '../utils/nodeStyle';
import StillLayoutWorker from './stillLayout.worker?worker&inline';
import { StillCardLoader, createCardLoader } from './stillCards';
import type { StillGrowRequest, StillGrowResponse, StillLayoutRequest, StillLayoutResponse } from './stillLayout.worker';
import { STILL_GROUP_BY_VALUES, StillGroupBy } from './stillLayout';
import {
	StillColorBy,
	StillGraph,
	StillPoint,
	StillRegionLink,
	StillSizeBy,
	StillTool,
	classesOf,
	guidelinesOf,
	createStillGraph,
} from './stillGraph';
import {
	MAX_BATCH,
	RelationChoice,
	canDeleteInstance,
	connectableClasses,
	loadMetadata,
	ontologyRelationsOf,
	relationChoices,
	relationStep,
	renameStep,
	writeName,
} from './stillActions';
import { HistoryStep, useStillHistory } from './useStillHistory';
import { useOptimisticCreates } from './optimisticCreates';
import { BoardPoint, BoardRead, BoardSaver, BoardSync, createBoardSaver, createBoardSync, glide, readBoard } from './boardPositions';
import { StillToolRail } from './StillToolRail';
import { StillEditPanel } from './StillEditPanel';
import { StillInstancePanel } from './StillInstancePanel';
import { StillRelationMenu } from './StillRelationMenu';
import { AddEntry, StillAddMenu } from './StillAddMenu';
import { RenameInput } from './StillOverlays';
import { StillMenu, StillMenuSection } from './StillMenu';
import { takesAnyClass } from '../../../../utils/ontologyClasses';

interface StillGraphViewerProps {
	useCaseId: string;
	instances: readonly Instance[];
	relations: readonly InstanceRelation[];
	pendingInstanceIds?: Set<string> | null;
	/** An instance asked for from outside, such as the search in the header: selected and brought into view. */
	requestedInstanceId?: string | null;
	/** Called once the requested instance is shown, so that it is not asked for again. */
	onRequestHandled?: () => void;
	/** Called when one instance is selected, or none: what the viewers of the host show. */
	onSelectionChange?: (instanceId: string | null, classificationId?: string | null) => void;
}

const SEARCH_LIMIT = 8;
const SETTINGS_KEY = 'gaeco.instanceGraph.webgl.v1';
/** Where places set by hand were once stored; given back to the browser's quota. */
const OLD_POSITIONS_KEY = 'gaeco.instanceGraph.webgl.positions.v1.';

const GROUP_LABELS: Record<StillGroupBy, string> = { hierarchy: 'Hierarchy', class: 'Class', guideline: 'Guideline' };
const COLOR_LABELS: Record<StillColorBy, string> = { access: 'Access', class: 'Class', guideline: 'Guideline' };
const COLOR_HINTS: Record<StillColorBy, string> = {
	access: 'What you may do with it',
	class: 'Its class',
	guideline: 'The guideline of its class',
};
/** The graph's buttons in the header: outlined, as tall as the search beside them. */
/** Quiet time after a change of the data before the circles grow round it, in milliseconds. */
const GROW_DELAY = 300;

/** The data as the layout worker takes it: the relations as indexes into the instances, with the places stored for the board. */
const layoutInput = (
	groupBy: StillGroupBy,
	instances: readonly Instance[],
	relations: readonly InstanceRelation[],
	known?: ReadonlyMap<string, StillPoint>,
): StillLayoutRequest => {
	const ids = instances.map(i => i.id ?? '');
	const places = known && known.size > 0 ? ids.map(id => known.get(id)) : undefined;
	const index = new Map(ids.map((id, i) => [id, i]));
	const predicateUris: string[] = [];
	const predicateIndex = new Map<string, number>();
	const predicateOf = (uri: string) => {
		let at = predicateIndex.get(uri);
		if (at === undefined) {
			at = predicateUris.length;
			predicateIndex.set(uri, at);
			predicateUris.push(uri);
		}
		return at;
	};
	const pairs = relations.flatMap(r => {
		const s = r.subjectId ? index.get(r.subjectId) : undefined;
		const o = r.objectId ? index.get(r.objectId) : undefined;
		return s === undefined || o === undefined ? [] : [[s, o, predicateOf(r.predicateUri ?? '')] as const];
	});
	return {
		groupBy,
		ids,
		names: instances.map(i => i.name ?? ''),
		classKeys: instances.map(i => i.classificationId ?? i.classificationName ?? ''),
		classNames: instances.map(i => i.classificationName ?? truncateUri(i.classificationId)),
		guidelines: instances.map(i => i.guidelineName ?? ''),
		subjects: Int32Array.from(pairs, p => p[0]),
		objects: Int32Array.from(pairs, p => p[1]),
		predicates: Int32Array.from(pairs, p => p[2]),
		predicateUris,
		known: places && {
			x: Float32Array.from(places, place => place?.x ?? 0),
			y: Float32Array.from(places, place => place?.y ?? 0),
			has: Uint8Array.from(places, place => (place ? 1 : 0)),
		},
	};
};

/** What arranging anew does to the places, which everyone looking at the grouping shares. */
const ARRANGE_HINT = 'For everyone looking at this grouping; places set by hand are given up.';

/** Instances added since the layout from which arranging anew is suggested, at least. */
const ARRANGE_SUGGESTED = 50;

const HEADER_BUTTON = {
	height: 36,
	borderRadius: '8px',
	textTransform: 'none',
	color: 'text.primary',
	borderColor: '#D5DAE3',
	bgcolor: '#FFFFFF',
	fontSize: 13,
	fontWeight: 500,
	px: 1.25,
	whiteSpace: 'nowrap',
	'&:hover': { borderColor: '#9AA3B2', bgcolor: '#F8F9FB' },
	'&[aria-expanded="true"]': { borderColor: 'primary.main' },
} as const;
const SIZE_HINTS: Record<StillSizeBy, string> = {
	layout: 'What it holds, as the layout gives it room',
	relations: 'How many relations it has',
};
const SIZE_LABELS: Record<StillSizeBy, string> = { layout: 'Layout', relations: 'Relations' };
const ACCESS_LABELS: [Accessibility, string][] = [
	[Accessibility.FullControl, 'Full control'],
	[Accessibility.ReadWrite, 'Read & write'],
	[Accessibility.ReadOnly, 'Read only'],
	[Accessibility.None, 'No access'],
];
const TOOL_KEYS: Record<string, StillTool> = { v: 'select', h: 'pan', l: 'lasso', n: 'create' };
const TOOL_HINTS: Record<StillTool, string> = {
	select: 'Click to select · Shift-click to add · drag to move · Shift-drag for a lasso · double-click a card to rename',
	pan: 'Drag anywhere to move the view · scroll to zoom',
	lasso: 'Draw round instances to select them · hold Shift to add to the selection',
	create: 'Click an empty spot to add an instance · click an instance, then another, to relate them',
};

/** Classes added last, offered first in the menu of what to add. */
const RECENT_ADDS = 5;

/** What is stored under the key, unchecked: storage is shared and may hold anything. */
const readJson = (key: string): unknown => {
	try {
		const raw = window.localStorage.getItem(key);
		return raw ? JSON.parse(raw) : undefined;
	} catch {
		return undefined;
	}
};

const writeJson = (key: string, value: unknown) => {
	try {
		window.localStorage.setItem(key, JSON.stringify(value));
	} catch {
		/* storage full or unavailable */
	}
};

interface Settings {
	groupBy: StillGroupBy;
	colorBy: StillColorBy;
	sizeBy: StillSizeBy;
	/** The classes added last, newest first. */
	recentAdds: string[];
}

const loadSettings = (useCaseId: string): Settings => {
	const read = readJson(`${SETTINGS_KEY}.${useCaseId}`);
	const stored: { groupBy?: unknown; colorBy?: unknown; sizeBy?: unknown; recentAdds?: unknown } =
		read && typeof read === 'object' ? read : {};
	return {
		groupBy: STILL_GROUP_BY_VALUES.find(value => value === stored.groupBy) ?? 'hierarchy',
		colorBy: stored.colorBy === 'class' || stored.colorBy === 'guideline' ? stored.colorBy : 'access',
		sizeBy: stored.sizeBy === 'relations' ? 'relations' : 'layout',
		recentAdds: Array.isArray(stored.recentAdds) ? stored.recentAdds.filter((key): key is string => typeof key === 'string') : [],
	};
};

const forgetStoredPositions = () => {
	try {
		const keys = Array.from({ length: window.localStorage.length }, (_, at) => window.localStorage.key(at));
		keys.forEach(key => key?.startsWith(OLD_POSITIONS_KEY) && window.localStorage.removeItem(key));
	} catch {
		/* storage unavailable */
	}
};

const keepPositions = (kept: Map<string, BoardPoint>, positions: ReadonlyMap<string, StillPoint>) =>
	positions.forEach(({ x, y }, id) => kept.set(id, { x, y, byHand: true }));

/**
 * Made outside the component, like the steps in stillActions, so that it holds no render's data.
 * Undoing and redoing save where they put the instances, as the move did.
 */
const moveStep = (
	still: StillGraph,
	kept: Map<string, BoardPoint>,
	positions: ReadonlyMap<string, StillPoint>,
	before: ReadonlyMap<string, StillPoint>,
	save: (positions: ReadonlyMap<string, StillPoint>) => void,
): HistoryStep => {
	const put = (to: ReadonlyMap<string, StillPoint>) => {
		still.moveNodes(to);
		keepPositions(kept, to);
		save(to);
	};
	return {
		label: positions.size === 1 ? 'Move' : `Move of ${positions.size.toLocaleString()} instances`,
		undo: () => put(before),
		redo: () => put(positions),
	};
};

/** The relations between the classes, one line per pair of class regions. */
const classLinks = (instances: readonly Instance[], relations: readonly InstanceRelation[]): StillRegionLink[] => {
	const classOf = new Map(instances.flatMap(i => (i.id ? [[i.id, i.classificationId ?? i.classificationName ?? ''] as const] : [])));
	const links = new Map<string, StillRegionLink>();
	relations.forEach(({ subjectId, objectId }) => {
		const a = subjectId ? classOf.get(subjectId) : undefined;
		const b = objectId ? classOf.get(objectId) : undefined;
		if (a === undefined || b === undefined || a === b) return;
		const key = a < b ? `${a}|${b}` : `${b}|${a}`;
		const link = links.get(key) ?? { from: `class:${a < b ? a : b}`, to: `class:${a < b ? b : a}`, count: 0 };
		link.count++;
		links.set(key, link);
	});
	return [...links.values()];
};

const toggled = <T,>(set: ReadonlySet<T>, value: T): ReadonlySet<T> => {
	const next = new Set(set);
	if (next.has(value)) next.delete(value);
	else next.add(value);
	return next;
};

interface Picker {
	point: StillPoint;
	choices: RelationChoice[];
	pick: (choice: RelationChoice) => void;
}

interface Deleting {
	loading: boolean;
	ids: string[];
	/** Selected instances that may not be deleted. */
	blocked: number;
	/** How many were selected, of which at most MAX_BATCH are looked at. */
	total: number;
}

/**
 * The graph as a workspace that holds still, drawn with WebGL: laid out once, every instance where
 * it was put, zooming from the whole use case down to cards of single instances. Grouped by
 * hierarchy, class or guideline, coloured by access or class, sized by layout or relations,
 * filtered by access and class. Instances are selected, moved, renamed, related, edited and deleted
 * in place, several at once where it makes sense; moves and edits can be undone.
 */
export function StillGraphViewer({
	useCaseId,
	instances: serverInstances,
	relations: serverRelations,
	pendingInstanceIds,
	requestedInstanceId,
	onRequestHandled,
	onSelectionChange,
}: Readonly<StillGraphViewerProps>) {
	const queryClient = useQueryClient();
	const { instances, relations, creating, standIns } = useOptimisticCreates(useCaseId, serverInstances, serverRelations);
	// Shown at once from the mutation (see optimisticCreates) until its create is handled.
	const { mutateAsync: createRelation } = useMutation({
		mutationKey: createRelationKey(useCaseId),
		mutationFn: (relation: CreateRelation) =>
			createRelationTracked(useCaseId, relation, {
				onSettled: () => forgetRelationCreate(queryClient, useCaseId, relation),
			}),
	});
	const { edits, isNodeView } = useInstances();
	// The host's properties viewer shows the selected instance; the panel stands in for it standalone.
	const hostEditsProperties = useHostEditsProperties();
	const { slot, layout: headerLayout } = useHeaderSlot();
	// In a narrower header the buttons show their icon, the choice as a tooltip.
	const compactHeader = headerLayout !== 'wide';
	const rootRef = useRef<HTMLDivElement>(null);
	const containerRef = useRef<HTMLDivElement>(null);
	const [still, setStill] = useState<StillGraph | null>(null);
	const [settings, setSettings] = useState(() => ({ useCaseId, ...loadSettings(useCaseId) }));
	if (settings.useCaseId !== useCaseId) setSettings({ useCaseId, ...loadSettings(useCaseId) });
	const { groupBy, colorBy, sizeBy } = settings;
	const [arrangeCount, setArrangeCount] = useState(0);
	const [laidOut, setLaidOut] = useState<string | null>(null);
	/** How many instances and relations the last layout placed by; those added since are only put next to what they are related to. */
	const [laidOutCount, setLaidOutCount] = useState({ instances: 0, relations: 0 });
	const [panelCollapsed, setPanelCollapsed] = useState(false);
	const [layoutFailed, setLayoutFailed] = useState<string | null>(null);
	const [timings, setTimings] = useState('');
	const [hiddenClasses, setHiddenClasses] = useState<ReadonlySet<string>>(new Set());
	const [hiddenAccess, setHiddenAccess] = useState<ReadonlySet<Accessibility>>(new Set());
	const [selection, setSelection] = useState<readonly string[]>([]);
	const [tool, setTool] = useState<StillTool>('select');
	const searchRef = useRef<HTMLInputElement>(null);
	const searchBoxRef = useRef<HTMLDivElement>(null);
	/** The line of the search's results chosen with the arrow keys. */
	const [searchActive, setSearchActive] = useState(0);
	/** Held, the space bar moves the view in every tool. */
	const [spaceHeld, setSpaceHeld] = useState(false);
	const [renaming, setRenaming] = useState<string | null>(null);
	const [picker, setPicker] = useState<Picker | null>(null);
	/** The line clicked, whose relations are listed where it was clicked. */
	const [edgeMenu, setEdgeMenu] = useState<{ pair: readonly [string, string]; point: StillPoint } | null>(null);
	const [deleting, setDeleting] = useState<Deleting | null>(null);
	/** While a relation is drawn, the card of the selection stays out of the way. */
	const [query, setQuery] = useState('');
	const deferredQuery = useDeferredValue(query.trim().toLowerCase());
	/** The places of the board shown, as stored and as set here since; the layout and new instances follow them. */
	const keptPositions = useRef(new Map<string, BoardPoint>());
	/** How the places of the board shown are saved, whether they may be, and which instances have one stored. */
	const board = useRef<{ saver: BoardSaver; canWrite: boolean; saved: Set<string> } | null>(null);
	const [canWrite, setCanWrite] = useState(false);
	/** Counts the times someone else arranged the board anew, which lays it out again here. */
	const [rearranged, setRearranged] = useState(0);
	/** Finishes the glide of announced places under way. */
	const gliding = useRef<(() => void) | null>(null);
	/** The Arrange that was laid out last. */
	const arranged = useRef(0);
	/** The data the circles were worked out for last, by the layout or after it. */
	const circled = useRef<{ instances: readonly Instance[]; relations: readonly InstanceRelation[] } | null>(null);
	/** The worker growing the circles, one at a time. */
	const growing = useRef<Worker | null>(null);
	const [grown, setGrown] = useState(0);
	/** The data the graph holds, so that it is not handed over twice. */
	const fed = useRef<{ instances: readonly Instance[]; relations: readonly InstanceRelation[] } | null>(null);
	/** The relation being drawn in the Create tool, with what the ontology allows from where it starts. */
	const linking = useRef<{ source: string; ontology?: readonly OntologyRelation[] } | null>(null);
	const [linkSource, setLinkSource] = useState<string | null>(null);
	const history = useStillHistory();

	const classes = useMemo(() => classesOf(instances), [instances]);
	const guidelineColours = useMemo(() => new Map(guidelinesOf(instances).map(entry => [entry.key, entry])), [instances]);
	const classesByGuideline = useMemo(() => {
		const guidelineOf = new Map<string, string>();
		instances.forEach(instance => {
			const key = instance.classificationId ?? instance.classificationName ?? '';
			if (!guidelineOf.has(key) && instance.guidelineName) guidelineOf.set(key, instance.guidelineName);
		});
		return classes.map(entry => ({ ...entry, group: guidelineOf.get(entry.key) ?? 'No guideline' }));
	}, [classes, instances]);
	const byId = useMemo(() => new Map(instances.flatMap(i => (i.id ? [[i.id, i] as const] : []))), [instances]);
	const dataRef = useLatestRef({ instances, relations, byId });
	const layoutKey = `${useCaseId}|${groupBy}|${arrangeCount}|${rearranged}`;
	const activeTool: StillTool = spaceHeld ? 'pan' : tool;
	const inCreate = activeTool === 'create';
	const { mutateAsync: createInstance } = useCreateInstance(useCaseId);
	const { data: classificationData } = useGetClassifications(useCaseId);
	/** The classes the user may create instances of, with their guideline, their count and their colour. */
	const creatable = useMemo((): AddEntry[] => {
		const shown = new Map(classes.map(entry => [entry.key, entry]));
		return (classificationData?.classifications ?? []).flatMap(c => {
			if (!c.id) return [];
			const own = shown.get(c.id);
			return [
				{
					key: c.id,
					classId: c.id,
					className: c.name || truncateUri(c.id),
					guidelineName: c.guidelineName || 'No guideline',
					count: own?.count ?? 0,
					swatch: own ? { fill: own.fill, border: own.border } : undefined,
				},
			];
		});
	}, [classificationData, classes]);
	/** The menu of what to add, where an empty spot was clicked; with the instance a relation was started at. */
	const [addMenu, setAddMenu] = useState<{ point: StillPoint; at: StillPoint; source?: string; entries: AddEntry[] } | null>(null);
	/** A new instance to be named on the canvas once the graph holds it. */
	const [nameNext, setNameNext] = useState<string | null>(null);

	const changeSettings = (next: Partial<Settings>) =>
		setSettings(previous => {
			const merged = { ...previous, ...next };
			writeJson(`${SETTINGS_KEY}.${useCaseId}`, {
				groupBy: merged.groupBy,
				colorBy: merged.colorBy,
				sizeBy: merged.sizeBy,
				recentAdds: merged.recentAdds,
			});
			return merged;
		});

	/** The menu of an instance, opened by right-clicking it. */
	const [instanceMenu, setInstanceMenu] = useState<{ id: string; point: StillPoint } | null>(null);
	const closeInstanceMenu = useCallback(() => setInstanceMenu(null), []);
	/** A menu of the toolbar, opened below its button or, for finding, by Ctrl+K. */
	const [toolbarMenu, setToolbarMenu] = useState<{
		kind: 'find' | 'group' | 'colour' | 'filter';
		point: StillPoint;
		anchor?: HTMLElement;
	} | null>(null);
	const closeToolbarMenu = useCallback(() => {
		setToolbarMenu(null);
		setQuery('');
	}, []);
	/** Opens a menu of the header below its button; the same button closes it again. */
	const openToolbarMenu = (kind: 'find' | 'group' | 'colour' | 'filter', button?: HTMLElement) => {
		if (toolbarMenu?.kind === kind) {
			closeToolbarMenu();
			return;
		}
		const root = rootRef.current?.getBoundingClientRect();
		const box = button?.getBoundingClientRect();
		const point = root && box ? { x: box.left - root.left, y: box.bottom - root.top + 6 } : { x: (root?.width ?? 600) / 2 - 170, y: 64 };
		setToolbarMenu({ kind, point, anchor: button });
	};

	const startRename = (id: string) => {
		const instance = byId.get(id);
		if (!instance) return;
		if (!hasWriteAccess(instance)) {
			notify({ severity: 'info', title: 'This instance is read only' });
			return;
		}
		setSelection([id]);
		setRenaming(id);
	};

	const rename = async (id: string, name: string) => {
		setRenaming(null);
		if (!still) return;
		try {
			// Undoing writes the name the server had, not one only buffered here.
			const before = await writeName(still, queryClient, useCaseId, id, byId.get(id)?.name ?? '', name);
			edits.clearEdit(id, INSTANCE_NAME_FIELD);
			notify({ severity: 'success', title: `Renamed to "${name}"` });
			history.push(renameStep(still, queryClient, useCaseId, id, before, name));
		} catch {
			notify({ severity: 'error', title: 'The name could not be saved' });
		}
	};

	const touchingOf = (instanceId: string) => relations.filter(r => r.subjectId === instanceId || r.objectId === instanceId);

	/** Starts a relation from an instance in the Create tool; the instances it may end at turn orange. */
	const startLink = (source: string) => {
		const instance = byId.get(source);
		if (!instance?.classificationId || !isAccessible(instance)) {
			notify({ severity: 'info', title: 'There is no access to this instance' });
			return;
		}
		linking.current = { source };
		setLinkSource(source);
		still?.setLinkSource(source);
		ontologyRelationsOf(queryClient, instance.classificationId)
			.then(ontology => {
				if (linking.current?.source !== source) return;
				linking.current.ontology = ontology;
				const allowed = connectableClasses(ontology, instance.classificationId!);
				const lookup = dataRef.current.byId;
				still?.setConnectable(id => {
					const target = lookup.get(id);
					return !!target?.classificationId && allowed(target.classificationId) && canCreateRelationBetween(instance, target);
				});
			})
			.catch(() => notify({ severity: 'error', title: 'The relations of this class could not be loaded' }));
	};

	const stopLink = useCallback(() => {
		linking.current = null;
		setLinkSource(null);
		still?.setLinkSource(null);
		still?.setConnectable(null);
	}, [still]);

	const chooseTool = (next: StillTool) => {
		if (next !== 'create') stopLink();
		setTool(next);
	};

	const fit = () => still?.fit();
	const arrange = () => setArrangeCount(count => count + 1);

	/** Starts a relation from an instance, in the Create tool. */
	const relateFrom = (id: string) => {
		setTool('create');
		startLink(id);
	};

	/** Creates an instance where the user clicked; once it is there, its name is typed on the canvas. */
	const createAt = async (point: StillPoint, entry: AddEntry, relation?: CreateWithRelation) => {
		still?.placeNextAt(point);
		try {
			const id = await createInstance({ name: entry.className, classificationId: entry.classId, relation });
			if (id) setNameNext(id);
		} catch {
			// The mutation tells the user.
		}
	};

	/** A click on an instance in the Create tool starts a relation there, or ends one. */
	const createClickInstance = (id: string) => {
		const source = linking.current?.source;
		if (!source) {
			startLink(id);
			return;
		}
		if (id === source) {
			stopLink();
			return;
		}
		const ontology = linking.current?.ontology;
		const from = byId.get(source);
		const to = byId.get(id);
		if (!ontology || !from || !to) return;
		const choices = relationChoices(ontology, from, to, touchingOf(source));
		if (!canCreateRelationBetween(from, to) || !choices.some(choice => !choice.exists)) {
			notify({
				severity: 'info',
				title: 'Neither the ontology nor your rights allow another relation between these two',
			});
			return;
		}
		stopLink();
		still?.setPendingLink({ source, target: id });
		setPicker({ point: still?.viewportPositionOf(id) ?? { x: 0, y: 0 }, choices, pick: choice => void relate(choice) });
	};

	/**
	 * A click on an empty spot in the Create tool opens the menu of what to add there: every class the
	 * user may create, or, from where a relation was started, the classes the ontology relates to it,
	 * once per relation.
	 */
	const createClickEmpty = (point: StillPoint) => {
		const at = still?.sigma.graphToViewport(point) ?? { x: 0, y: 0 };
		const source = linking.current?.source;
		if (!source) {
			setAddMenu({ point, at, entries: creatable });
			return;
		}
		const ontology = linking.current?.ontology;
		const from = byId.get(source);
		if (!ontology || !from?.classificationId) return;
		const byClass = new Map(creatable.map(entry => [entry.classId, entry]));
		const entries = new Map<string, AddEntry>();
		ontology.forEach(relation => {
			if (!relation.predicateId) return;
			const outgoing = relation.subjectId === from.classificationId;
			const other = outgoing ? relation.objectId : relation.objectId === from.classificationId ? relation.subjectId : undefined;
			// A domain or range of owl:Thing takes every class.
			const targets = takesAnyClass(other) ? creatable : [other ? byClass.get(other) : undefined];
			const label = relation.label || truncateUri(relation.predicateId);
			targets.forEach(entry => {
				if (!entry) return;
				const key = `${entry.classId}|${relation.predicateId}|${outgoing ? 'from' : 'to'}`;
				if (!entries.has(key)) entries.set(key, { ...entry, key, relationLabel: `${outgoing ? '→' : '←'} ${label}` });
			});
		});
		stopLink();
		setAddMenu({ point, at, source, entries: [...entries.values()] });
	};

	const pickAdd = (entry: AddEntry) => {
		const menu = addMenu;
		setAddMenu(null);
		if (!menu) return;
		if (!menu.source) {
			changeSettings({ recentAdds: [entry.key, ...settings.recentAdds.filter(key => key !== entry.key)].slice(0, RECENT_ADDS) });
			void createAt(menu.point, entry);
			return;
		}
		const [, predicateUri, way] = entry.key.split('|');
		void createAt(menu.point, entry, { instanceId: menu.source, predicateUri, direction: way === 'from' ? Direction.From : Direction.To });
	};

	const closeAddMenu = useCallback(() => setAddMenu(null), []);

	const closePicker = useCallback(() => {
		setPicker(null);
		still?.setPendingLink(null);
	}, [still]);

	const relate = async (choice: RelationChoice) => {
		closePicker();
		const step = relationStep(queryClient, useCaseId, choice, createRelation);
		try {
			await step.redo();
			const { subjectId, objectId, label } = choice;
			notify({
				severity: 'success',
				title: `Related: ${byId.get(subjectId)?.name || 'Unnamed'} ${label} ${byId.get(objectId)?.name || 'Unnamed'}`,
			});
			history.push(step);
		} catch {
			notify({ severity: 'error', title: 'The relation could not be created' });
		}
	};

	const nameOf = (id: string) => byId.get(id)?.name || byId.get(id)?.classificationName || 'Unnamed';

	/** Removes a relation as a step to undo, which its notice offers too. */
	const removeRelation = async (relation: InstanceRelation) => {
		const { subjectId, objectId, predicateUri } = relation;
		if (!subjectId || !objectId || !predicateUri) return;
		const label = relation.label ?? truncateUri(predicateUri);
		const created = relationStep(queryClient, useCaseId, { subjectId, objectId, predicateUri, label, exists: true }, createRelation);
		const step: HistoryStep = { label: `Removal of "${label}"`, undo: created.redo, redo: created.undo };
		try {
			await step.redo();
			history.push(step);
			notify({
				severity: 'success',
				title: `Removed: ${nameOf(subjectId)} ${label} ${nameOf(objectId)}`,
				action: { label: 'Undo', onClick: () => history.undoStep(step) },
				// Time to reach the button: a notice does not pause while hovered.
				closeAfterMs: 8000,
			});
		} catch {
			notify({ severity: 'error', title: 'The relation could not be removed' });
		}
	};

	/** Offers the relations the ontology allows between two instances, where the user pointed. */
	const offerRelations = async (sourceId: string, targetId: string, point: StillPoint) => {
		const from = byId.get(sourceId);
		const to = byId.get(targetId);
		if (!from?.classificationId || !to) return;
		try {
			const ontology = await ontologyRelationsOf(queryClient, from.classificationId);
			const touching = relations.filter(r => r.subjectId === sourceId || r.objectId === sourceId);
			const choices = relationChoices(ontology, from, to, touching);
			if (!choices.some(choice => !choice.exists)) {
				notify({ severity: 'info', title: 'The ontology allows no further relation between these two' });
				return;
			}
			setPicker({ point, choices, pick: choice => void relate(choice) });
		} catch {
			notify({ severity: 'error', title: 'The relations of this class could not be loaded' });
		}
	};

	const closeEdgeMenu = useCallback(() => setEdgeMenu(null), []);

	/** Looks at most MAX_BATCH instances over: which of them may be deleted. */
	const requestDelete = async (ids: readonly string[]) => {
		if (ids.length === 0) return;
		const looked = ids.slice(0, MAX_BATCH);
		setDeleting({ loading: true, ids: [], blocked: 0, total: ids.length });
		try {
			const metadata = new Map((await loadMetadata(useCaseId, looked)).map(entry => [entry.id ?? '', entry]));
			const deletable = looked.filter(id => canDeleteInstance(byId.get(id), metadata.get(id)));
			setDeleting({ loading: false, ids: deletable, blocked: looked.length - deletable.length, total: ids.length });
		} catch {
			setDeleting(null);
			notify({ severity: 'error', title: 'The instances could not be loaded' });
		}
	};

	const confirmDelete = async () => {
		const ids = deleting?.ids ?? [];
		setDeleting(null);
		if (ids.length === 0) return;
		// Recorded, not applied yet: they leave the graph with the change notification, and a notice
		// tells how the delete ended.
		const failed = await deleteInstancesTracked(useCaseId, ids);
		const sent = new Set(ids.filter(id => !failed.includes(id)));
		sent.forEach(id => edits.discardInstance(id));
		setSelection(current => current.filter(id => !sent.has(id)));
		if (failed.length > 0)
			notify({ severity: 'error', title: `${failed.length} of ${ids.length} instances could not be deleted` });
	};

	/** Grows the circles round what was added or related since; once more when the data changed meanwhile. */
	const grow = useLatestRef(() => {
		if (!still || growing.current) return;
		const { instances: current, relations: currentRelations } = dataRef.current;
		if (circled.current?.instances === current && circled.current.relations === currentRelations) return;
		const input = layoutInput(groupBy, current, currentRelations);
		const { placement, regions } = still.placementOf(input.ids);
		const request: StillGrowRequest = { ...input, kind: 'grow', placement, regions };
		const worker = new StillLayoutWorker();
		growing.current = worker;
		const finish = () => {
			worker.terminate();
			if (growing.current === worker) growing.current = null;
		};
		worker.onmessage = (event: MessageEvent<StillGrowResponse>) => {
			finish();
			const parents = new Map<string, string>();
			event.data.parents.forEach((parent, index) => parent >= 0 && parents.set(input.ids[index], input.ids[parent]));
			still.setGrowth(parents, event.data.regions, new Map(event.data.sizes));
			circled.current = { instances: current, relations: currentRelations };
			// Looked at again, for what changed while growing.
			setGrown(count => count + 1);
		};
		worker.onerror = finish;
		worker.postMessage(request, [
			request.subjects.buffer,
			request.objects.buffer,
			placement.x.buffer,
			placement.y.buffer,
			placement.size.buffer,
			placement.laidOutParents.buffer,
		]);
	});

	/** Whether a menu was shown when the canvas was pressed: the press closes it, the click does nothing else. */
	const closedMenuOnPress = useRef(false);
	useEffect(() => {
		const container = containerRef.current;
		if (!container) return;
		const press = () => {
			closedMenuOnPress.current = !!rootRef.current?.querySelector('[role="menu"]');
		};
		container.addEventListener('pointerdown', press, true);
		return () => container.removeEventListener('pointerdown', press, true);
	}, []);
	const consumeClosingClick = () => {
		const closed = closedMenuOnPress.current;
		closedMenuOnPress.current = false;
		return closed;
	};

	const handlers = useLatestRef({
		nodeClick: (id: string, additive: boolean) => {
			if (consumeClosingClick()) return;
			if (inCreate) {
				createClickInstance(id);
				return;
			}
			setSelection(current => (additive ? (current.includes(id) ? current.filter(other => other !== id) : [...current, id]) : [id]));
		},
		stageClick: (point: StillPoint, additive: boolean) => {
			if (consumeClosingClick()) return;
			if (inCreate) {
				createClickEmpty(point);
				return;
			}
			if (!additive) setSelection([]);
		},
		doubleClick: (id: string) => startRename(id),
		contextMenu: (id: string, point: StillPoint) => setInstanceMenu({ id, point }),
		edgeClick: (pair: readonly [string, string], point: StillPoint) => {
			if (consumeClosingClick()) return;
			setEdgeMenu({ pair, point });
		},
		moved: (positions: Map<string, StillPoint>, before: Map<string, StillPoint>) => {
			if (!still) return;
			const save = (to: ReadonlyMap<string, StillPoint>) => {
				if (!board.current?.canWrite) return;
				to.forEach((_, id) => board.current?.saved.add(id));
				board.current.saver.save(Placement.Move, to);
			};
			keepPositions(keptPositions.current, positions);
			save(positions);
			history.push(moveStep(still, keptPositions.current, positions, before, save));
		},
		lasso: (ids: string[], additive: boolean) =>
			setSelection(current => (additive ? [...new Set([...current, ...ids])] : ids)),
	});

	useEffect(forgetStoredPositions, []);

	// The values on the cards, read for the cards in view, per use case.
	const cardLoader = useRef<StillCardLoader | null>(null);
	useEffect(() => {
		if (!still) return;
		const loader = createCardLoader(
			ids => InstancesService.getInstanceCards(useCaseId, ids),
			details => still.setCardDetails(details),
		);
		cardLoader.current = loader;
		loader.setInstances(dataRef.current.byId);
		still.setCardDetails(new Map());
		return () => {
			loader.stop();
			cardLoader.current = null;
		};
	}, [still, useCaseId, dataRef]);
	useEffect(() => {
		cardLoader.current?.setInstances(byId);
	}, [byId]);

	// One renderer for as long as the view lives.
	useEffect(() => {
		const container = containerRef.current;
		if (!container) return;
		const created = createStillGraph(container, {
			onNodeClick: (id, additive) => handlers.current.nodeClick(id, additive),
			onStageClick: (point, additive) => handlers.current.stageClick(point, additive),
			onNodeDoubleClick: id => handlers.current.doubleClick(id),
			onNodeContextMenu: (id, point) => handlers.current.contextMenu(id, point),
			onEdgeClick: (pair, point) => handlers.current.edgeClick(pair, point),
			onNodesMoved: (positions, before) => handlers.current.moved(positions, before),
			onLasso: (ids, additive) => handlers.current.lasso(ids, additive),
			onCardsInView: ids => cardLoader.current?.inView(ids),
		});
		setStill(created);
		return () => {
			created.destroy();
			setStill(null);
		};
	}, [handlers]);

	/**
	 * Saves where instances without a stored place were put - by the layout, next to what they are
	 * related to, or where they were created - so that everyone sees them there.
	 */
	const saveUnplaced = (graph: StillGraph, ids: Iterable<string>) => {
		const current = board.current;
		if (!current?.canWrite) return;
		const placed = new Map<string, StillPoint>();
		for (const id of ids) {
			if (current.saved.has(id)) continue;
			const at = graph.positionOf(id);
			if (!at) continue;
			placed.set(id, at);
			current.saved.add(id);
			keptPositions.current.set(id, { ...at, byHand: false });
		}
		current.saver.save(Placement.Place, placed);
	};
	const saveUnplacedRef = useLatestRef(saveUnplaced);

	// Laid out once per use case and grouping, by the places stored for that board, or anew when asked
	// to arrange; then kept up to date with what is saved on the board.
	const hasData = instances.length > 0;
	useEffect(() => {
		if (!still || !hasData) return;
		growing.current?.terminate();
		growing.current = null;
		// Arranging anew gives up the stored places of this board, for everyone, and with them what
		// could be undone.
		const arrange = arrangeCount !== arranged.current;
		arranged.current = arrangeCount;
		history.clear();

		let worker: Worker | null = null;
		let sync: BoardSync | null = null;
		let stopped = false;
		const saver = createBoardSaver(useCaseId, groupBy, () =>
			notify({ id: 'places-not-saved', severity: 'error', title: 'The places could not be saved' }),
		);
		/** Announcements that came while the board was read and laid out. */
		const missed: (PositionsChanged | null)[] = [];
		const stopListening = onPositionsChanged((changed, change) => {
			if (changed !== useCaseId) return;
			if (sync) sync.receive(change);
			else missed.push(change);
		});

		/** Places saved on the board, glided to; a place of this tab still to be sent wins over them. */
		const place = (positions: Map<string, BoardPoint>) => {
			const from = new Map<string, StillPoint>();
			const to = new Map<string, StillPoint>();
			positions.forEach((at, id) => {
				if (saver.waits(id)) return;
				keptPositions.current.set(id, at);
				board.current?.saved.add(id);
				const now = still.positionOf(id);
				// Saved to a hundredth, so what this tab saved itself comes back where it is.
				if (!now || (Math.abs(now.x - at.x) <= 0.01 && Math.abs(now.y - at.y) <= 0.01)) return;
				from.set(id, now);
				to.set(id, at);
			});
			if (to.size === 0) return;
			gliding.current?.();
			gliding.current = glide(still.moveNodes, from, to);
		};

		const layOut = (stored: BoardRead | null) => {
			if (stopped) return;
			const { instances: current, relations: currentRelations } = dataRef.current;
			const started = performance.now();
			const kept: Map<string, BoardPoint> = arrange || !stored ? new Map() : stored.positions;
			keptPositions.current = kept;
			const writable = !!stored?.canWrite;
			board.current = { saver, canWrite: writable, saved: new Set(kept.keys()) };
			setCanWrite(writable);

			const request = layoutInput(groupBy, current, currentRelations, kept);
			worker = new StillLayoutWorker();
			worker.onmessage = (event: MessageEvent<StillLayoutResponse>) => {
				still.setData(current, currentRelations, event.data, kept);
				still.setRegions(event.data.regions, groupBy === 'hierarchy' ? [] : classLinks(current, currentRelations));
				// What changed while laying out is taken over without moving anything.
				const latest = dataRef.current;
				if (latest.instances !== current || latest.relations !== currentRelations) {
					still.setData(latest.instances, latest.relations, undefined, kept);
				}
				fed.current = { instances: latest.instances, relations: latest.relations };
				const ids = latest.instances.flatMap(instance => (instance.id ? [instance.id] : []));
				if (arrange && writable) {
					const all = new Map(ids.flatMap(id => {
						const at = still.positionOf(id);
						return at ? [[id, at] as const] : [];
					}));
					all.forEach((at, id) => kept.set(id, { ...at, byHand: false }));
					all.forEach((_, id) => board.current?.saved.add(id));
					saver.save(Placement.Arrange, all);
				} else saveUnplacedRef.current(still, ids);
				setTimings(`layout ${Math.round(performance.now() - started)} ms`);
				setLaidOutCount({ instances: current.length, relations: currentRelations.length });
				circled.current = { instances: current, relations: currentRelations };
				setLaidOut(layoutKey);

				sync = createBoardSync({
					useCaseId,
					board: groupBy,
					sequence: stored?.sequence ?? 0,
					onPlaced: place,
					onArranged: () => setRearranged(count => count + 1),
				});
				missed.splice(0).forEach(change => sync?.receive(change));
			};
			worker.onerror = () => {
				setLayoutFailed(layoutKey);
				notify({ severity: 'error', title: 'The graph could not be laid out' });
			};
			const { known } = request;
			worker.postMessage(request, [
				request.subjects.buffer,
				request.objects.buffer,
				...(known ? [known.x.buffer, known.y.buffer, known.has.buffer] : []),
			]);
		};
		// Without the stored places, as for a user without a right in the use case, the graph is laid
		// out here only and may not be moved.
		readBoard(useCaseId, groupBy).then(layOut, () => layOut(null));

		return () => {
			stopped = true;
			worker?.terminate();
			stopListening();
			sync?.stop();
			saver.stop();
			gliding.current?.();
			gliding.current = null;
			board.current = null;
			growing.current?.terminate();
			growing.current = null;
		};
		// The layout follows the data only on purpose; later changes are taken over below.
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [still, hasData, layoutKey]);

	// Changes of the data after the layout: new instances placed, gone ones removed, nothing moved.
	useEffect(() => {
		if (!still || laidOut !== layoutKey) return;
		if (fed.current?.instances === instances && fed.current.relations === relations) return;
		// An instance the server has just named stays where it was shown while it was created.
		standIns.forEach((standIn, id) => {
			const at = still.positionOf(standIn);
			if (at) keptPositions.current.set(id, at);
		});
		still.setData(instances, relations, undefined, keptPositions.current);
		fed.current = { instances, relations };
		saveUnplacedRef.current(still, instances.flatMap(instance => (instance.id ? [instance.id] : [])));
	}, [still, instances, relations, standIns, laidOut, layoutKey, saveUnplacedRef]);

	// Circles grow round what was added or related after the layout, once the data holds still a moment.
	useEffect(() => {
		if (!still || laidOut !== layoutKey || groupBy !== 'hierarchy') return;
		const timer = window.setTimeout(() => grow.current(), GROW_DELAY);
		return () => window.clearTimeout(timer);
	}, [still, instances, relations, laidOut, layoutKey, groupBy, grow, grown]);

	// After the data, so that an instance just named takes over the place it was drawn at.
	useEffect(() => {
		still?.setCreating(creating.instances, creating.relations);
	}, [still, creating]);

	const styleContext = useMemo(() => ({ pendingInstanceIds }), [pendingInstanceIds]);
	useEffect(() => {
		still?.setStyle({
			colorBy,
			sizeBy,
			hiddenClasses,
			hiddenAccess,
			context: styleContext,
			dragWithChildren: groupBy === 'hierarchy',
			movable: canWrite,
			hideEdgesBetweenClasses: groupBy !== 'hierarchy',
		});
	}, [still, colorBy, sizeBy, hiddenClasses, hiddenAccess, styleContext, groupBy, laidOut, canWrite]);

	useEffect(() => {
		still?.setTool(activeTool);
	}, [still, activeTool]);

	// Instances that are gone leave the selection.
	const shownSelection = useMemo(() => selection.filter(id => byId.has(id)), [selection, byId]);
	useEffect(() => {
		still?.select(shownSelection);
	}, [still, shownSelection]);

	const single = shownSelection.length === 1 ? byId.get(shownSelection[0]) : undefined;

	// One selected instance is reported, a lasso of several is not; only while the graph is shown, and
	// only when it changed: showing the graph again is no new choice, and reporting its old selection
	// would replace one made meanwhile in another view or a viewer.
	const singleId = single?.id ?? null;
	const singleClassification = single?.classificationId ?? null;
	const lastReported = useRef<string | null>(null);
	useEffect(() => {
		if (!isNodeView || lastReported.current === singleId) return;
		lastReported.current = singleId;
		onSelectionChange?.(singleId, singleClassification);
	}, [isNodeView, singleId, singleClassification, onSelectionChange]);

	/** Instances and relations added since the last layout; once they are many, arranging anew is suggested. */
	const unarranged = laidOut === layoutKey ? Math.max(0, instances.length - laidOutCount.instances) : 0;
	const unarrangedRelations = laidOut === layoutKey ? Math.max(0, relations.length - laidOutCount.relations) : 0;
	const arrangeSuggested =
		unarranged >= Math.max(ARRANGE_SUGGESTED, laidOutCount.instances * 0.05) ||
		unarrangedRelations >= Math.max(ARRANGE_SUGGESTED, laidOutCount.relations * 0.05);

	/** A new instance, zoomed in on until it reads as a card: far out in a large graph it would not be seen. */
	const [zoomNext, setZoomNext] = useState<string | null>(null);
	if (nameNext && byId.has(nameNext)) {
		setNameNext(null);
		setSelection([nameNext]);
		setRenaming(nameNext);
		setZoomNext(nameNext);
	}
	useEffect(() => {
		if (zoomNext) still?.zoomTo(zoomNext);
	}, [still, zoomNext]);

	const edgeRelations = useMemo(() => {
		if (!edgeMenu) return [];
		const [a, b] = edgeMenu.pair;
		return relations.filter(r => (r.subjectId === a && r.objectId === b) || (r.subjectId === b && r.objectId === a));
	}, [edgeMenu, relations]);
	// Once its last relation is removed, the line is gone and so is its list.
	if (edgeMenu && edgeRelations.length === 0) setEdgeMenu(null);
	useEffect(() => {
		still?.markEdge(edgeMenu?.pair ?? null);
	}, [still, edgeMenu]);
	/** The other end of the marked line, when the selected instance is one end. */
	const markedPartner = edgeMenu && single?.id && edgeMenu.pair.includes(single.id) ? edgeMenu.pair.find(id => id !== single.id) : undefined;
	const keyboard = useLatestRef((event: KeyboardEvent) => {
		// The graph stays mounted, hidden, while the table is shown, and must not delete or undo there.
		if (!rootRef.current?.getClientRects().length) return;
		const target = event.target as HTMLElement;
		if (target.closest('input, textarea, select, [contenteditable="true"]')) return;
		if (target !== document.body && !rootRef.current?.contains(target)) return;
		// The panel's buttons and lists take their own keys; Delete there must not delete the instance.
		if (target.closest('[data-workspace-panel]')) return;
		const key = event.key.toLowerCase();
		const command = event.ctrlKey || event.metaKey;
		if (command && key === 'z' && !event.shiftKey) {
			event.preventDefault();
			void history.undo();
			return;
		}
		if (command && (key === 'y' || (key === 'z' && event.shiftKey))) {
			event.preventDefault();
			void history.redo();
			return;
		}
		if (command && key === 'k') {
			event.preventDefault();
			searchRef.current?.focus();
			return;
		}
		if (command || event.altKey) return;
		if (event.code === 'Space') {
			event.preventDefault();
			if (!event.repeat) setSpaceHeld(true);
			return;
		}
		const grouping = STILL_GROUP_BY_VALUES[Number(key) - 1];
		if (grouping) {
			changeSettings({ groupBy: grouping });
			return;
		}
		if (key === 'f') {
			fit();
			return;
		}
		if (key === 'r' && single?.id) {
			relateFrom(single.id);
			return;
		}
		if (TOOL_KEYS[key]) {
			chooseTool(TOOL_KEYS[key]);
			return;
		}
		// Enter on a focused button presses the button.
		if (event.key === 'Enter' && single?.id && !target.closest('button')) {
			event.preventDefault();
			startRename(single.id);
			return;
		}
		if ((event.key === 'Delete' || event.key === 'Backspace') && shownSelection.length > 0) {
			event.preventDefault();
			void requestDelete(shownSelection);
			return;
		}
		if (event.key === 'Escape') {
			if (picker) closePicker();
			else if (instanceMenu) closeInstanceMenu();
			else if (toolbarMenu) closeToolbarMenu();
			else if (edgeMenu) closeEdgeMenu();
			else if (addMenu) closeAddMenu();
			else if (linking.current) stopLink();
			else if (still?.cancelGesture()) return;
			else if (inCreate) chooseTool('select');
			else setSelection([]);
		}
	});
	useEffect(() => {
		const onKey = (event: KeyboardEvent) => keyboard.current(event);
		const onKeyUp = (event: KeyboardEvent) => {
			if (event.code === 'Space') setSpaceHeld(false);
		};
		const onBlur = () => setSpaceHeld(false);
		window.addEventListener('keydown', onKey);
		window.addEventListener('keyup', onKeyUp);
		window.addEventListener('blur', onBlur);
		return () => {
			window.removeEventListener('keydown', onKey);
			window.removeEventListener('keyup', onKeyUp);
			window.removeEventListener('blur', onBlur);
		};
	}, [keyboard]);


	/** The instances of that name, the largest on the graph first: a building before its rooms. */
	const matches = useMemo(() => {
		if (deferredQuery.length < 2 || !still) return [];
		return instances
			.flatMap(instance =>
				instance.id && (instance.name ?? '').toLowerCase().includes(deferredQuery) ? [{ instance, size: still.sizeOf(instance.id) }] : [],
			)
			.sort((a, b) => b.size - a.size)
			.slice(0, SEARCH_LIMIT)
			.map(({ instance }) => instance);
		// The sizes change with what they are sized by.
		// eslint-disable-next-line react-hooks/exhaustive-deps
	}, [deferredQuery, instances, still, sizeBy, laidOut]);

	/** The zoom of the view, against the whole graph, as the controls at the bottom left show it. */
	const [zoom, setZoom] = useState(100);
	useEffect(() => {
		if (!still) return;
		const camera = still.sigma.getCamera();
		const update = () => setZoom(Math.round(100 / camera.ratio));
		camera.on('updated', update);
		return () => {
			camera.off('updated', update);
		};
	}, [still]);

	/** The colour a class is drawn in: its own, or its guideline's while coloured by guideline. */
	const swatchOf = (entry: { fill: string; border: string; group: string }) =>
		(colorBy === 'guideline' && guidelineColours.get(entry.group)) || { fill: entry.fill, border: entry.border };

	const searchSections: StillMenuSection[] = [
		{
			title: 'Instances',
			items: matches.flatMap(match =>
				match.id
					? [
							{
								key: match.id,
								label: match.name || 'Unnamed',
								secondary: [match.classificationName, match.guidelineName].filter(Boolean).join(' · '),
								onSelect: () => {
									closeToolbarMenu();
									searchRef.current?.blur();
									focus(match.id!);
								},
							},
						]
					: [],
			),
		},
		{
			title: 'Classes · select all',
			items:
				deferredQuery.length < 2
					? []
					: classesByGuideline
							.filter(entry => entry.name.toLowerCase().includes(deferredQuery))
							.sort((a, b) => b.count - a.count)
							.slice(0, SEARCH_LIMIT)
							.map(entry => ({
								key: `class|${entry.key}`,
								label: entry.name,
								secondary: entry.group,
								swatch: swatchOf(entry),
								meta: entry.count.toLocaleString(),
								onSelect: () => {
									closeToolbarMenu();
									searchRef.current?.blur();
									selectClass(entry.key);
								},
							})),
		},
	];
	const searchChoices = searchSections.flatMap(section => section.items);

	/** Selects every shown instance of a class. */
	const selectClass = (key: string) =>
		setSelection(
			instances.flatMap(instance =>
				instance.id &&
				(instance.classificationId ?? instance.classificationName ?? '') === key &&
				!hiddenAccess.has(instance.accessibility ?? Accessibility.None)
					? [instance.id]
					: [],
			),
		);

	const focus = (id: string) => {
		still?.focus(id);
		setSelection([id]);
		setQuery('');
	};

	// Asked for from outside, it is selected once the graph is laid out and holds it: adjusted while
	// rendering, then brought into view and reported as handled.
	const request = requestedInstanceId && still && laidOut === layoutKey && byId.has(requestedInstanceId) ? requestedInstanceId : null;
	const [takenRequest, setTakenRequest] = useState<string | null>(null);
	if (request !== takenRequest) {
		setTakenRequest(request);
		if (request) setSelection([request]);
	}
	useEffect(() => {
		if (!request) return;
		still?.focus(request);
		onRequestHandled?.();
	}, [request, still, onRequestHandled]);

	const accessCounts = useMemo(() => {
		const counts = new Map<Accessibility, number>();
		instances.forEach(i => {
			const access = i.accessibility ?? Accessibility.None;
			counts.set(access, (counts.get(access) ?? 0) + 1);
		});
		return counts;
	}, [instances]);
	const accessEntries = useMemo(
		() =>
			ACCESS_LABELS.filter(([access]) => accessCounts.has(access)).map(([access, label]) => ({
				key: access,
				name: label,
				count: accessCounts.get(access) ?? 0,
				fill: accessFillColor({ accessibility: access }),
				border: accessBorderColor({ accessibility: access }),
			})),
		[accessCounts],
	);

	const menuInstance = instanceMenu ? byId.get(instanceMenu.id) : undefined;
	const menuNeighbourCount = instanceMenu && still ? still.neighboursOf(instanceMenu.id).length : 0;

	const selectedInstances = useMemo(() => shownSelection.flatMap(id => byId.get(id) ?? []), [shownSelection, byId]);

	return (
		<div ref={rootRef} className="relative h-full w-full overflow-hidden" style={{ fontFamily: 'Inter, system-ui, sans-serif' }}>
			<div ref={containerRef} className="absolute inset-0" />

			{laidOut !== layoutKey && hasData && (
				<div className="pointer-events-none absolute inset-0 flex items-center justify-center text-sm text-gray-500">
					{layoutFailed === layoutKey
						? 'The graph could not be laid out'
						: `Laying out ${instances.length.toLocaleString()} instances…`}
				</div>
			)}

			{/* The controls of the graph sit in the header, while the graph is shown. */}
			{slot &&
				isNodeView &&
				createPortal(
					<>
						<Box
							ref={searchBoxRef}
							sx={{
								display: 'flex',
								alignItems: 'center',
								...(headerLayout === 'narrow' ? { flex: '1 1 auto', minWidth: 0 } : { width: compactHeader ? 220 : 300 }),
								height: 36,
								px: 1.25,
								gap: 1,
								border: 1,
								borderColor: toolbarMenu?.kind === 'find' ? 'primary.main' : '#D5DAE3',
								borderRadius: '8px',
								color: '#5B6576',
								'&:hover': { borderColor: toolbarMenu?.kind === 'find' ? 'primary.main' : '#9AA3B2' },
							}}
						>
							<SearchIcon fontSize="small" />
							<InputBase
								inputRef={searchRef}
								value={query}
								placeholder="Search instances and classes"
								inputProps={{ 'aria-label': 'Search instances and classes' }}
								onFocus={() => toolbarMenu?.kind !== 'find' && openToolbarMenu('find', searchBoxRef.current ?? undefined)}
								onChange={event => {
									setQuery(event.target.value);
									setSearchActive(0);
									if (toolbarMenu?.kind !== 'find') openToolbarMenu('find', searchBoxRef.current ?? undefined);
								}}
								onKeyDown={event => {
									if (event.key === 'ArrowDown' || event.key === 'ArrowUp') {
										event.preventDefault();
										if (searchChoices.length > 0) {
											setSearchActive(current => (current + (event.key === 'ArrowDown' ? 1 : searchChoices.length - 1)) % searchChoices.length);
										}
									} else if (event.key === 'Enter') {
										event.preventDefault();
										searchChoices[searchActive]?.onSelect?.();
									} else if (event.key === 'Escape') {
										closeToolbarMenu();
										searchRef.current?.blur();
									}
								}}
								sx={{ flex: 1, fontSize: 13 }}
							/>
							{!compactHeader && (
								<Box component="kbd" sx={{ px: 0.5, fontSize: 11, fontFamily: 'inherit', border: 1, borderColor: 'divider', borderRadius: 0.75 }}>
									Ctrl K
								</Box>
							)}
						</Box>
						<Tooltip title={compactHeader ? `Group: ${GROUP_LABELS[groupBy]}` : ''}>
							<Button
								variant="outlined"
								size="small"
								aria-haspopup="menu"
								aria-expanded={toolbarMenu?.kind === 'group'}
								aria-label={`Group: ${GROUP_LABELS[groupBy]}`}
								endIcon={<ArrowDropDownIcon />}
								sx={{ ...HEADER_BUTTON, flexShrink: 0, minWidth: 0 }}
								onClick={event => openToolbarMenu('group', event.currentTarget)}
							>
								{compactHeader ? (
									<AccountTreeOutlinedIcon fontSize="small" />
								) : (
									<>
										<Box component="span" sx={{ color: 'text.secondary', mr: 0.75 }}>
											Group
										</Box>
										{GROUP_LABELS[groupBy]}
									</>
								)}
							</Button>
						</Tooltip>
						<Tooltip title={compactHeader ? `Colour: ${COLOR_LABELS[colorBy]}` : ''}>
							<Button
								variant="outlined"
								size="small"
								aria-haspopup="menu"
								aria-expanded={toolbarMenu?.kind === 'colour'}
								aria-label={`Colour: ${COLOR_LABELS[colorBy]}`}
								endIcon={<ArrowDropDownIcon />}
								sx={{ ...HEADER_BUTTON, flexShrink: 0, minWidth: 0 }}
								onClick={event => openToolbarMenu('colour', event.currentTarget)}
							>
								{compactHeader ? (
									<PaletteOutlinedIcon fontSize="small" />
								) : (
									<>
										<Box component="span" sx={{ color: 'text.secondary', mr: 0.75 }}>
											Colour
										</Box>
										{COLOR_LABELS[colorBy]}
									</>
								)}
							</Button>
						</Tooltip>
						<Tooltip title={compactHeader ? 'Filter' : ''}>
							<Button
								variant="outlined"
								size="small"
								aria-haspopup="menu"
								aria-expanded={toolbarMenu?.kind === 'filter'}
								aria-label="Filter"
								startIcon={compactHeader ? undefined : <FilterListIcon />}
								sx={{ ...HEADER_BUTTON, flexShrink: 0, minWidth: 0 }}
								onClick={event => openToolbarMenu('filter', event.currentTarget)}
							>
								{compactHeader ? <FilterListIcon fontSize="small" /> : 'Filter'}
								{hiddenAccess.size + hiddenClasses.size > 0 && (
									<Box component="span" sx={{ color: 'text.secondary', ml: 0.75 }}>
										{compactHeader ? '' : '· '}
										{(hiddenAccess.size + hiddenClasses.size).toLocaleString()}
										{compactHeader ? '' : ' hidden'}
									</Box>
								)}
							</Button>
						</Tooltip>
					</>,
					slot,
				)}

			{/* What the graph holds, out of the way at the top left. */}
			<Typography
				variant="caption"
				sx={{ position: 'absolute', left: 16, top: 12, zIndex: 20, color: '#5B6576', pointerEvents: 'none' }}
			>
				{instances.length.toLocaleString()} instances · {relations.length.toLocaleString()} relations
			</Typography>

			{/* Zooming and fitting, at the bottom left, as the bottom right belongs to the help. */}
			<Paper
				elevation={3}
				sx={{ position: 'absolute', left: 16, bottom: 16, zIndex: 20, display: 'flex', flexDirection: 'column', alignItems: 'center', p: 0.5, borderRadius: '10px' }}
			>
				<Tooltip placement="right" title="Zoom in">
					<IconButton size="small" aria-label="Zoom in" onClick={() => still?.sigma.getCamera().animatedZoom({ duration: 200 })}>
						<AddIcon fontSize="small" />
					</IconButton>
				</Tooltip>
				<Typography variant="caption" color="text.secondary" title={timings} sx={{ fontSize: 11, py: 0.25 }}>
					{zoom.toLocaleString()} %
				</Typography>
				<Tooltip placement="right" title="Zoom out">
					<IconButton size="small" aria-label="Zoom out" onClick={() => still?.sigma.getCamera().animatedUnzoom({ duration: 200 })}>
						<RemoveIcon fontSize="small" />
					</IconButton>
				</Tooltip>
				<Tooltip placement="right" title="Show everything (F)">
					<IconButton size="small" aria-label="Show everything" onClick={fit}>
						<FitScreenIcon fontSize="small" />
					</IconButton>
				</Tooltip>
				<Divider flexItem sx={{ my: 0.5 }} />
				<Tooltip
					placement="right"
					title={
						<>
							<div className="font-semibold">Arrange everything anew</div>
							<div>
								{arrangeSuggested
									? `${unarranged.toLocaleString()} instances and ${unarrangedRelations.toLocaleString()} relations were added since; what is new was only put next to what it is related to. `
									: ''}
								{canWrite ? ARRANGE_HINT : 'You may only look at the places in this use case.'}
							</div>
						</>
					}
				>
					<span>
						<IconButton
							size="small"
							aria-label="Arrange everything anew"
							disabled={!canWrite}
							onClick={arrange}
							sx={arrangeSuggested ? { bgcolor: 'primary.main', color: 'primary.contrastText', '&:hover': { bgcolor: 'primary.dark' } } : undefined}
						>
							<BubbleChartOutlinedIcon fontSize="small" />
						</IconButton>
					</span>
				</Tooltip>
			</Paper>

			{toolbarMenu?.kind === 'find' && (
				<StillMenu
					point={toolbarMenu.point}
					anchor={toolbarMenu.anchor}
					sections={searchSections}
					active={searchActive}
					onActiveChange={setSearchActive}
					empty={query.trim().length < 2 ? 'Type two letters or more of a name.' : 'Nothing has that name.'}
					width={360}
					onClose={closeToolbarMenu}
				/>
			)}
			{toolbarMenu?.kind === 'group' && (
				<StillMenu
					point={toolbarMenu.point}
					anchor={toolbarMenu.anchor}
					title="Group by"
					sections={[
						{
							items: STILL_GROUP_BY_VALUES.map((value, at) => ({
								key: value,
								label: GROUP_LABELS[value],
								checked: value === groupBy,
								meta: String(at + 1),
								onSelect: () => {
									changeSettings({ groupBy: value });
									closeToolbarMenu();
								},
							})),
						},
						{
							items: [
								{
									key: 'arrange',
									label: 'Arrange everything anew',
									secondary: canWrite ? ARRANGE_HINT : 'You may only look at the places',
									disabled: !canWrite,
									onSelect: () => {
										arrange();
										closeToolbarMenu();
									},
								},
							],
						},
					]}
					width={280}
					onClose={closeToolbarMenu}
				/>
			)}
			{toolbarMenu?.kind === 'colour' && (
				<StillMenu
					point={toolbarMenu.point}
					anchor={toolbarMenu.anchor}
					sections={[
						{
							title: 'Colour by',
							items: (['access', 'class', 'guideline'] as const).map(value => ({
								key: value,
								label: COLOR_LABELS[value],
								secondary: COLOR_HINTS[value],
								checked: value === colorBy,
								onSelect: () => {
									changeSettings({ colorBy: value });
									closeToolbarMenu();
								},
							})),
						},
						{
							title: 'Size by',
							items: (['layout', 'relations'] as const).map(value => ({
								key: value,
								label: SIZE_LABELS[value],
								secondary: SIZE_HINTS[value],
								checked: value === sizeBy,
								onSelect: () => {
									changeSettings({ sizeBy: value });
									closeToolbarMenu();
								},
							})),
						},
					]}
					width={280}
					onClose={closeToolbarMenu}
				/>
			)}
			{toolbarMenu?.kind === 'filter' && (
				<StillMenu
					point={toolbarMenu.point}
					anchor={toolbarMenu.anchor}
					title="Show"
					searchPlaceholder={classesByGuideline.length > 8 ? 'Search classes…' : undefined}
					sections={[
						{
							title: 'Access',
							items: accessEntries.map(entry => ({
								key: entry.key,
								label: entry.name,
								swatch: { fill: entry.fill, border: entry.border },
								meta: entry.count.toLocaleString(),
								checked: !hiddenAccess.has(entry.key),
								onSelect: () => setHiddenAccess(previous => toggled(previous, entry.key)),
							})),
						},
						...[...new Set(classesByGuideline.map(entry => entry.group))].sort().map(group => ({
							title: group,
							items: classesByGuideline
								.filter(entry => entry.group === group)
								.map(entry => ({
									key: entry.key,
									label: entry.name,
									swatch: swatchOf(entry),
									meta: entry.count.toLocaleString(),
									checked: !hiddenClasses.has(entry.key),
									onSelect: () => setHiddenClasses(previous => toggled(previous, entry.key)),
								})),
						})),
					]}
					footer={
						hiddenAccess.size + hiddenClasses.size > 0 && (
							<Box sx={{ px: 1, py: 0.5 }}>
								<Button
									size="small"
									onClick={() => {
										setHiddenAccess(new Set());
										setHiddenClasses(new Set());
									}}
									sx={{ textTransform: 'none' }}
								>
									Show all
								</Button>
							</Box>
						)
					}
					width={300}
					onClose={closeToolbarMenu}
				/>
			)}

			<StillToolRail
				tool={activeTool}
				onTool={chooseTool}
				nextUndo={history.nextUndo}
				nextRedo={history.nextRedo}
				onUndo={() => void history.undo()}
				onRedo={() => void history.redo()}
			/>

			{/* One panel: the selected instance, many edited together, or what the graph holds. */}
			{single && !hostEditsProperties && (
				<StillInstancePanel
					useCaseId={useCaseId}
					instance={single}
					relations={relations}
					instancesById={byId}
					collapsed={panelCollapsed}
					onCollapsedChange={setPanelCollapsed}
					onClose={() => setSelection([])}
					onShow={focus}
					onDelete={() => single.id && void requestDelete([single.id])}
					onRemoveRelation={relation => void removeRelation(relation)}
					markedPartnerId={markedPartner}
				/>
			)}

			{(inCreate || shownSelection.length < 2) && (
				<div className="pointer-events-none absolute bottom-3 left-1/2 z-20 -translate-x-1/2 rounded-full bg-gray-900/80 px-3.5 py-1.5 text-xs text-white">
					{linkSource
						? `From ${nameOf(linkSource)}: click an orange instance to relate, or an empty spot to add a related one · Esc stops`
						: TOOL_HINTS[tool]}
				</div>
			)}

			{addMenu && (
				<StillAddMenu
					point={addMenu.at}
					title={addMenu.source ? `Add, related to ${nameOf(addMenu.source)}` : 'Add'}
					entries={addMenu.entries}
					recent={addMenu.source ? [] : settings.recentAdds}
					onPick={pickAdd}
					onClose={closeAddMenu}
				/>
			)}

			{shownSelection.length > 1 && (
				<StillEditPanel
					key={`${shownSelection.length}|${shownSelection[0]}|${shownSelection[shownSelection.length - 1]}`}
					useCaseId={useCaseId}
					instances={selectedInstances}
					onClose={() => setSelection([])}
					onNarrow={setSelection}
					onDelete={() => void requestDelete(shownSelection)}
					onWritten={history.push}
					collapsed={panelCollapsed}
					onCollapsedChange={setPanelCollapsed}
				/>
			)}

			{edgeMenu && byId.get(edgeMenu.pair[0]) && byId.get(edgeMenu.pair[1]) && edgeRelations.length > 0 && (
				<StillRelationMenu
					point={edgeMenu.point}
					first={byId.get(edgeMenu.pair[0])!}
					second={byId.get(edgeMenu.pair[1])!}
					relations={edgeRelations}
					mayChange={canCreateRelationBetween(byId.get(edgeMenu.pair[0]), byId.get(edgeMenu.pair[1]))}
					onRemove={relation => void removeRelation(relation)}
					onAdd={() => {
						const [a, b] = edgeMenu.pair;
						closeEdgeMenu();
						void offerRelations(a, b, edgeMenu.point);
					}}
					onClose={closeEdgeMenu}
				/>
			)}

			{renaming && still && (
				<RenameInput
					key={renaming}
					still={still}
					instanceId={renaming}
					initial={byId.get(renaming)?.name ?? ''}
					onCommit={name => void rename(renaming, name)}
					onCancel={() => setRenaming(null)}
				/>
			)}

			{picker && (
				<StillMenu
					point={{ x: picker.point.x + 8, y: picker.point.y + 8 }}
					title="Relate with"
					searchPlaceholder={picker.choices.length > 8 ? 'Search relations…' : undefined}
					sections={[
						{
							items: picker.choices.map(choice => ({
								key: `${choice.subjectId}|${choice.predicateUri}|${choice.objectId}`,
								label: choice.label,
								secondary: `${nameOf(choice.subjectId)} → ${nameOf(choice.objectId)}`,
								meta: choice.exists ? 'exists' : undefined,
								disabled: choice.exists,
								onSelect: () => {
									closePicker();
									picker.pick(choice);
								},
							})),
						},
					]}
					width={300}
					onClose={closePicker}
				/>
			)}

			<Dialog open={!!deleting} onClose={() => setDeleting(null)}>
				<DialogTitle>
					{deleting?.loading
						? 'Delete instances?'
						: !deleting?.ids.length
							? 'Nothing to delete'
							: deleting.ids.length === 1
								? 'Delete 1 instance?'
								: `Delete ${deleting.ids.length} instances?`}
				</DialogTitle>
				<DialogContent>
					{deleting?.loading ? (
						<DialogContentText>Checking what may be deleted…</DialogContentText>
					) : (
						<>
							<DialogContentText>
								{deleting?.ids.length
									? 'They are deleted with their relations. An instance another source, e.g. an import, still delivers stays and can only be deleted there.'
									: 'None of the selected instances may be deleted.'}
							</DialogContentText>
							{!!deleting?.blocked && (
								<DialogContentText sx={{ mt: 1 }}>
									{deleting.blocked === 1 ? '1 selected instance stays' : `${deleting.blocked} selected instances stay`}: without
									write access, or holding read-only values.
								</DialogContentText>
							)}
							{(deleting?.total ?? 0) > MAX_BATCH && (
								<DialogContentText sx={{ mt: 1 }}>
									Only the first {MAX_BATCH} of {deleting?.total.toLocaleString()} selected instances are deleted at once.
								</DialogContentText>
							)}
						</>
					)}
				</DialogContent>
				<DialogActions>
					<Button onClick={() => setDeleting(null)}>Cancel</Button>
					<Button
						variant="contained"
						color="error"
						disabled={!deleting || deleting.loading || deleting.ids.length === 0}
						onClick={() => void confirmDelete()}
					>
						Delete
					</Button>
				</DialogActions>
			</Dialog>

			{instanceMenu && menuInstance && (
				<StillMenu
					point={instanceMenu.point}
					title="Instance"
					header={
						<>
							<Typography variant="body2" noWrap sx={{ fontWeight: 600 }}>
								{menuInstance.name || 'Unnamed'}
							</Typography>
							<Typography variant="caption" color="text.secondary" component="div" noWrap>
								{[menuInstance.classificationName, menuInstance.guidelineName].filter(Boolean).join(' · ')}
							</Typography>
						</>
					}
					sections={[
						{
							items: [
								{
									key: 'rename',
									label: 'Rename',
									meta: 'Enter',
									icon: <EditOutlinedIcon fontSize="small" />,
									disabled: !hasWriteAccess(menuInstance),
									onSelect: () => {
										closeInstanceMenu();
										startRename(instanceMenu.id);
									},
								},
								{
									key: 'relate',
									label: 'Relate to…',
									meta: 'R',
									icon: <LinkIcon fontSize="small" />,
									disabled: !isAccessible(menuInstance),
									onSelect: () => {
										closeInstanceMenu();
										relateFrom(instanceMenu.id);
									},
								},
								{
									key: 'neighbours',
									label: `Show neighbours (${menuNeighbourCount.toLocaleString()})`,
									icon: <HubOutlinedIcon fontSize="small" />,
									disabled: menuNeighbourCount === 0,
									onSelect: () => {
										closeInstanceMenu();
										setSelection([instanceMenu.id]);
										still?.focus(instanceMenu.id);
									},
								},
							],
						},
						{
							items: [
								{
									key: 'delete',
									label: 'Delete',
									meta: 'Del',
									danger: true,
									icon: <DeleteOutlinedIcon fontSize="small" />,
									disabled: !hasWriteAccess(menuInstance),
									onSelect: () => {
										closeInstanceMenu();
										void requestDelete([instanceMenu.id]);
									},
								},
							],
						},
					]}
					width={260}
					onClose={closeInstanceMenu}
				/>
			)}
		</div>
	);
}
