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
	InstanceService_Domain_Models_Enums_Accessibility as Accessibility,
	InstanceService_Api_Dto_Instance as Instance,
} from '../../../../services/instance'

/** How an instance looks on the graph: its colours and its label. */

/** Fill colour by what the user may do with the instance. */
export const accessFillColor = (instance: Instance): string => {
	switch (instance.accessibility) {
		case Accessibility.None:
			return '#FAF3F0'
		case Accessibility.ReadOnly:
			return '#f49393'
		case Accessibility.FullControl:
			return '#b0ffbd'
		case Accessibility.ReadWrite:
			return '#fff7b0'
	}
	return '#FAF3F0'
}

/** Border colour by what the user may do with the instance. */
export const accessBorderColor = (instance: Instance): string => {
	switch (instance.accessibility) {
		case Accessibility.None:
			return '#FAF3F0'
		case Accessibility.ReadOnly:
			return '#b95f61'
		case Accessibility.FullControl:
			return '#3b8f98'
		case Accessibility.ReadWrite:
			return '#c5bf7b'
	}
	return '#FAF3F0'
}

/** Border of an instance a relation being drawn may end at. */
export const CONNECTABLE_BORDER_COLOR = '#f57c00'
/** Border of an instance holding values that are not saved yet. */
const PENDING_BORDER_COLOR = '#ed6c02'

const MAX_LABEL_LENGTH = 35

/** The name as shown in the node; long names are cut so the node keeps its size. */
export const nodeLabel = (name?: string | null): string => {
	if (name && name.length > MAX_LABEL_LENGTH) return `${name.slice(0, 32)}...`
	return name ?? ''
}

export interface NodeStyleContext {
	/** Instances with values that are not saved yet. */
	pendingInstanceIds?: Set<string> | null
}

export interface NodeStyle {
	fillColor: string
	borderColor: string
}

/** Colours of one instance: by its access rights, and marked while it holds unsaved values. */
export const nodeStyle = (instance: Instance, { pendingInstanceIds }: NodeStyleContext): NodeStyle => ({
	fillColor: accessFillColor(instance),
	borderColor: instance.id && pendingInstanceIds?.has(instance.id) ? PENDING_BORDER_COLOR : accessBorderColor(instance),
})

/** The last segment of a URI, which is what the ontology names a relation by. */
export const truncateUri = (uri?: string | null): string =>
	uri?.split(/[/#]/).filter(Boolean).pop() || uri || ''
