// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { TourPanel } from './Tour'

export const TOUR_KEY = 'instance'
export const TOUR_MODULE_NAME = 'Instances'

/**
 * Describes this module and its place in gaeco - nothing beyond it. No pointers to other
 * modules or to tools outside the platform.
 *
 * The panel is non-modal, so the steps are written to be carried out while it is open.
 * Kept as data, not JSX, so the wording can be revised without touching a component.
 */
export const TOUR_PANELS: TourPanel[] = [
	{
		title: 'From classifications to objects',
		body: 'The guideline describes classifications in the abstract. Instances are the actual objects behind them — one specific portfolio, its buildings, its rooms — created and connected here as a graph.',
	},
	{
		title: 'Start with a UseCase',
		body: 'Choose one in the toolbar at the top left. The canvas stays empty until you do: the UseCase decides which part of the graph is shown to you, through the access rights configured for it.',
	},
	{
		title: 'Finding your way',
		body: 'The graph shows the whole UseCase at once, each instance in a place of its own, like a whiteboard. Scroll to zoom, drag an empty spot to move the view, and press F to see everything again. Circles hold what belongs together — a portfolio with its buildings, a building with its storeys — and up close an instance turns into a card with its values and how much of it is filled in.',
	},
	{
		title: 'Search, Group, Colour, Filter',
		body: 'The controls at the top right work on the graph. Search, or Ctrl+K, jumps to an instance or selects all of a class. Group lays it out by hierarchy, class or guideline (keys 1, 2, 3), Colour shows access rights, classes or guidelines, and Filter hides classes or access rights.',
	},
	{
		title: 'Creating an instance',
		body: 'Choose Create on the left, or press N, and click an empty spot. Pick a class from the menu there, grouped by guideline, and type the name right on the new instance; the panel at the top right shows it to be filled in.',
	},
	{
		title: 'Creating a relationship',
		body: 'Still in Create, click the instance you want to start from — a line then follows your cursor. Click a second instance to connect the two and pick a relationship the ontology permits, or an empty spot to add a new instance already connected to the first.',
	},
	{
		title: 'When a connection is refused',
		body: 'Only the instances that may be connected turn orange: the ontology and your access rights decide. Any other shows a blocked cursor and ignores the click.',
	},
	{
		title: 'Editing an instance',
		body: 'Click an instance: the panel at the top right shows its properties, a group per property set with how many are filled. Editable lists only what you may change, Empty what is still missing. Edits are collected until you press Save. Shift-click or draw a lasso (L) to select several and change what they have in common at once.',
	},
	{
		title: 'Moving and arranging',
		body: 'Drag an instance to move it, with everything it holds. Where you drop it is saved, and everyone who opens the use case sees it there. Ctrl+Z takes back moves, renames, new relations and edits. What is added while the graph is open, as by an import, is put next to what it is related to; Arrange at the bottom left lays everything out anew for everyone, and is highlighted once much was added.',
	},
	{
		title: 'Deleting',
		body: 'Right-click an instance and choose Delete, or select it and press Delete. Click a line between two instances to remove one of its relations, or to add another.',
	},
	{
		title: 'The table view',
		body: 'The switch next to the UseCase shows the same instances as a table. Choosing a classification in the table toolbar adds its properties as columns, grouped the same way as in the dialog, and the table can be exported as CSV.',
	},
	{
		title: 'Editing in the table',
		body: 'Double-click a cell to change it, like in a spreadsheet. Edits are collected until you press Save, and Discard drops them. Ticking rows offers to delete them together.',
	},
	{
		title: 'If something is missing',
		body: 'Classifications you cannot select, or properties you cannot edit, are usually not a fault: the access rights of your user group decide what is offered here.',
	},
]
