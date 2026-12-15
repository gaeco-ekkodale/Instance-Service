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
} from '../services/instance';

/**
 * Whether the classification of the instance carries at least one writable property.
 * FullControl means every property is writable, ReadWrite a mix of read and write.
 */
export const hasWriteAccess = (instance?: Instance | null): boolean =>
	instance?.accessibility === Accessibility.FullControl ||
	instance?.accessibility === Accessibility.ReadWrite;

/** Whether the instance is visible to the user at all. */
export const isAccessible = (instance?: Instance | null): boolean =>
	!!instance?.accessibility && instance.accessibility !== Accessibility.None;

/**
 * Whether a relation may be drawn between these two instances. A relation is a link rather
 * than a change to the properties of either side, so one writable side is enough: write to
 * write, mixed to write, mixed to read and write to read all pass. Only read to read does
 * not, and neither does anything involving an instance without rights.
 *
 * Mirrors AccessRightHelper.CanCreateRelations on the server, which has the final say.
 */
export const canCreateRelationBetween = (
	source?: Instance | null,
	target?: Instance | null,
): boolean =>
	isAccessible(source) &&
	isAccessible(target) &&
	(hasWriteAccess(source) || hasWriteAccess(target));
