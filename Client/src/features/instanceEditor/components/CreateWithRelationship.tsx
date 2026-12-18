// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { Select, MenuItem, FormControl, InputLabel } from '@mui/material';
import {
	InstanceService_Domain_Models_Enums_Direction as Direction,
	type InstanceService_Api_Dto_Ontology_RelationDTO as RelationDTO,
} from '../../../services/instance';
import { useEffect, useMemo, useState } from 'react';
import { useGetRelations } from '../../../hooks';
import { endTakes } from '../../../utils/ontologyClasses';

interface CreateWithRelationshipProps {
	selectedClassificationId: string;
	sourceNodeClassificationId: string;
	setRelation: (label: RelationDTO, direction?: Direction) => void;
}

interface RelationValue {
	direction: Direction;
	predicateId: string;
}

const onePerPredicate = (relations: RelationDTO[] | undefined) =>
	[...new Map((relations ?? []).map(relation => [relation.predicateId, relation])).values()];

export const CreateWithRelationship = ({ sourceNodeClassificationId, selectedClassificationId, setRelation }: CreateWithRelationshipProps) => {
	const [value, setValue] = useState<string>('');

	const { data: possibleRelations } = useGetRelations(selectedClassificationId);

	const decodedClassificationId = decodeURIComponent(selectedClassificationId);

	// A domain or range of owl:Thing takes either class; a predicate is offered once per direction.
	const lrRelations = useMemo(() => onePerPredicate(possibleRelations?.filter(relation =>
		endTakes(relation.subjectId, sourceNodeClassificationId) &&
		endTakes(relation.objectId, decodedClassificationId)
	)), [possibleRelations, sourceNodeClassificationId, decodedClassificationId]);

	const rlRelations = useMemo(() => onePerPredicate(possibleRelations?.filter(relation =>
		endTakes(relation.subjectId, decodedClassificationId) &&
		endTakes(relation.objectId, sourceNodeClassificationId)
	)), [possibleRelations, sourceNodeClassificationId, decodedClassificationId]);

	/** The only possible relation, which is then selected without asking. */
	const onlyRelation = useMemo((): { relation: RelationDTO; direction: Direction } | null => {
		if (lrRelations.length + rlRelations.length !== 1) return null;
		return lrRelations.length === 1
			? { relation: lrRelations[0], direction: Direction.From }
			: { relation: rlRelations[0], direction: Direction.To };
	}, [lrRelations, rlRelations]);

	// Auto-select when there is exactly one possible relation. The shown value is adjusted
	// while rendering; the parent learns about it from the effect below.
	// Starts out unset, so a relation that is already known on the first render counts too.
	const [prevOnlyRelation, setPrevOnlyRelation] = useState<typeof onlyRelation | undefined>(undefined);
	if (onlyRelation !== prevOnlyRelation) {
		setPrevOnlyRelation(onlyRelation);
		if (onlyRelation) {
			const v: RelationValue = { direction: onlyRelation.direction, predicateId: onlyRelation.relation.predicateId ?? '' };
			setValue(JSON.stringify(v));
		}
	}

	useEffect(() => {
		if (onlyRelation) setRelation(onlyRelation.relation, onlyRelation.direction);
	}, [onlyRelation, setRelation]);

	const SplitRelationUrl = (relationUrl?: string | null) => {
		return relationUrl?.split('/').pop() ?? '';
	};

	return (
		<FormControl className='w-full' size="small">
			<InputLabel size="small">Connection</InputLabel>
			<Select
				labelId="Connection Type"
				className="select_parent"
				label="ConnectionType"
				size="small"
				value={value || ''}
				onChange={(e) => {
					const selectedValue = e.target.value;
					setValue(selectedValue);

					if (selectedValue !== '') {

						try {
							const relationValue: RelationValue = JSON.parse(selectedValue);

							if (relationValue.direction === Direction.From) {
								const selectedRelation = lrRelations.find((relation) => relation.predicateId === relationValue.predicateId);
								if (selectedRelation) setRelation(selectedRelation, relationValue.direction);
							} else if (relationValue.direction === Direction.To) {
								const selectedRelation = rlRelations.find((relation) => relation.predicateId === relationValue.predicateId);
								if (selectedRelation) setRelation(selectedRelation, relationValue.direction);
							}
						} catch {
							console.log("Parsing values of MenuItems failed");
						}
					}
				}}
			>
				{lrRelations?.map((relation) => {
					const displayText = `(${SplitRelationUrl(sourceNodeClassificationId)})-[${relation.label || SplitRelationUrl(relation.predicateId)}]->(${SplitRelationUrl(decodedClassificationId)})`;
					const value: RelationValue = { direction: Direction.From, predicateId: relation.predicateId ?? '' };
					return (
						<MenuItem
							key={`lr-${relation.predicateId}`}
							value={JSON.stringify(value)}
						>
							{displayText}
						</MenuItem>
					);
				})}
				{rlRelations?.map((relation) => {
					const displayText = `(${SplitRelationUrl(sourceNodeClassificationId)})<-[${relation.label || SplitRelationUrl(relation.predicateId)}]-(${SplitRelationUrl(decodedClassificationId)})`;
					const value: RelationValue = { direction: Direction.To, predicateId: relation.predicateId ?? '' };
					return (
						<MenuItem
							key={`rl-${relation.predicateId}`}
							value={JSON.stringify(value)}
						>
							{displayText}
						</MenuItem>
					);
				})}
			</Select>
		</FormControl>
	);
};
