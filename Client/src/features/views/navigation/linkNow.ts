// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { InstanceService_Api_Dto_RelationOutcomeStatus as RelationOutcomeStatus, RelationsService } from '../../../services/instance'
import { apiErrorMessage } from '../../../utils/apiErrorMessage'
import { graphWrites } from '../../graphWrites/graphWrites'
import { notify } from '../../progress/progressBoard'
import { skipReasonText, type RelationRef } from './usePageDraft'

/** Writes links at once, for lists without a page draft; reports what was skipped. */
export async function linkNow(useCaseId: string, relations: RelationRef[]): Promise<void> {
	try {
		const result = await RelationsService.applyRelationChanges(useCaseId, {
			remove: [],
			create: relations.map(({ subjectId, predicateUri, objectId }) => ({ subjectId, predicateUri, objectId })),
		})
		graphWrites.track(result, { instanceIds: [...new Set(relations.map(relation => relation.subjectId))] })
		const skipped = (result.relations ?? []).filter(outcome => outcome.status === RelationOutcomeStatus.Skipped)
		if (skipped.length === 0) notify({ severity: 'success', title: `${relations.length} ${relations.length === 1 ? 'link' : 'links'} sent` })
		else
			notify({
				severity: 'warning',
				title: `${skipped.length} of ${relations.length} links not made: ${skipReasonText[skipped[0].reason ?? ''] ?? 'The relation could not be changed.'}`,
			})
	} catch (error) {
		notify({ severity: 'error', title: apiErrorMessage(error, 'The links could not be made.') })
	}
}
