// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useMemo } from 'react';
import { useGetGraph, useGetInstance } from '../../hooks';
import type { InstanceService_Api_Dto_Instance as Instance } from '../../services/instance';
import { hasWriteAccess } from '../../utils/relationRights';
import { useInstances } from '../instances/instancesContext';
import { INSTANCE_NAME_FIELD, normalizeEditValue, type InstanceEdits } from '../instances/useInstanceEdits';

/**
 * Edits one instance through the page's edit buffer, like a table cell: it holds no values of
 * its own, so every change is kept when the editor closes and is written by Save in the header.
 */
export const useInstanceEditor = (instanceId: string | null | undefined, useCaseId: string | null | undefined) => {
	const { edits, instanceData } = useInstances();
	// The graph node carries the accessibility and the guideline of the classification,
	// neither of which is part of the instance metadata. Taken from what the view shows, or else
	// from the whole graph, which under a filter is read only for this.
	const shown = useMemo(() => instanceData.find(instance => instance.id === instanceId), [instanceData, instanceId]);
	const { data: graph } = useGetGraph(useCaseId, !shown);
	const graphInstance = useMemo(
		() => shown ?? graph?.instances?.find(instance => instance.id === instanceId),
		[shown, graph, instanceId],
	);
	return useInstanceFields(instanceId, useCaseId, edits, graphInstance);
};

/**
 * Edits one instance through the given edit buffer. `access` is the instance as the graph lists
 * it, with its accessibility, which decides what may be written.
 */
export const useInstanceFields = (
	instanceId: string | null | undefined,
	useCaseId: string | null | undefined,
	edits: InstanceEdits,
	access: Instance | undefined,
) => {
	const { data: node, isLoading } = useGetInstance(instanceId, useCaseId);
	const id = instanceId ?? '';

	/** What is buffered for this instance, no matter which view produced it. */
	const bufferedFields = edits.getInstanceEdits(id);

	const shownName = bufferedFields[INSTANCE_NAME_FIELD] ?? node?.name ?? '';

	/** Stored values with the buffered ones on top, as the property editor expects them. */
	const shownProperties = useMemo(() => {
		const values: Record<string, unknown> = {};
		node?.properties?.forEach(property => {
			if (property.name) values[property.name] = property.value;
		});
		Object.entries(bufferedFields).forEach(([field, value]) => {
			if (field !== INSTANCE_NAME_FIELD) values[field] = value;
		});
		return values;
	}, [node, bufferedFields]);

	const storedValue = (field: string) =>
		field === INSTANCE_NAME_FIELD
			? node?.name
			: node?.properties?.find(property => property.name === field)?.value;

	/**
	 * Buffers one field. A value edited back to the stored one is dropped from the buffer
	 * instead of being counted as an unsaved change.
	 */
	const bufferField = (field: string, value: unknown) => {
		if (!id) return;
		if (normalizeEditValue(value) === normalizeEditValue(storedValue(field))) edits.clearEdit(id, field);
		else edits.setEdit(id, field, value);
	};

	/** The property editor reports its whole map, so the changed fields are picked out. */
	const bufferProperties = (next: Record<string, unknown>) =>
		Object.entries(next)
			.filter(([field, value]) => normalizeEditValue(value) !== normalizeEditValue(shownProperties[field]))
			.forEach(([field, value]) => bufferField(field, value));

	const writeRight = hasWriteAccess(access);
	const hasFilledReadOnlyProperty = node?.properties?.some(p => p.isReadOnly === true && !!p.value) ?? false;
	const deleteRight = !isLoading && node != null && writeRight && !hasFilledReadOnlyProperty;

	/** Without write rights every field is shown locked, so nothing can be buffered. */
	const editorProperties = useMemo(
		() =>
			writeRight
				? node?.properties ?? undefined
				: node?.properties?.map(property => ({ ...property, isReadOnly: true })),
		[node, writeRight],
	);

	return {
		node,
		isLoading,
		graphInstance: access,
		bufferedFields,
		/** Names of the fields with a value that is not saved yet. */
		pendingFields: useMemo(() => new Set(Object.keys(bufferedFields)), [bufferedFields]),
		shownName,
		shownProperties,
		bufferField,
		bufferProperties,
		writeRight,
		deleteRight,
		editorProperties,
		/** Drops what is buffered for this instance, also once it is deleted, so a later save does not write it. */
		reset: () => edits.discardInstance(id),
	};
};
