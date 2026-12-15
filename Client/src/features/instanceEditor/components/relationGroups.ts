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
	InstanceService_Api_Dto_Instance as Instance,
	InstanceService_Api_Dto_InstanceRelation as InstanceRelation,
} from '../../../services/instance';
import { truncateUri } from '../../views/graph/utils/nodeStyle';

export interface RelationGroup {
	key: string;
	title: string;
	entries: { other: Instance; relation: InstanceRelation }[];
}

/** The relations of an instance by direction and predicate, the largest group first. */
export const groupRelations = (
	instanceId: string,
	relations: readonly InstanceRelation[],
	instancesById: ReadonlyMap<string, Instance>,
): RelationGroup[] => {
	const found = new Map<string, RelationGroup>();
	relations.forEach(relation => {
		const outgoing = relation.subjectId === instanceId;
		if (!outgoing && relation.objectId !== instanceId) return;
		const other = instancesById.get((outgoing ? relation.objectId : relation.subjectId) ?? '');
		if (!other || other.id === instanceId) return;
		const predicate = relation.label ?? truncateUri(relation.predicateUri);
		const key = `${outgoing}|${predicate}`;
		const group = found.get(key) ?? { key, title: `${outgoing ? '→' : '←'} ${predicate}`, entries: [] };
		group.entries.push({ other, relation });
		found.set(key, group);
	});
	return [...found.values()].sort((a, b) => b.entries.length - a.entries.length);
};

/** Identifies a relation by its ends and predicate. */
export const relationKeyOf = (relation: InstanceRelation) =>
	`${relation.subjectId ?? ''}|${relation.predicateUri ?? ''}|${relation.objectId ?? ''}`;
