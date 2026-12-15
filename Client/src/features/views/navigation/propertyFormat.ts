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
	Guideline_Model_Enums_StorageType as StorageType,
	InstanceService_Domain_Models_Navigation_FilterOperator as FilterOperator,
	type InstanceService_Api_Dto_MetadataProperty as MetadataProperty,
	type InstanceService_Api_Dto_SchemaProperty as SchemaProperty,
	type InstanceService_Domain_Models_Navigation_PropertyFilter as PropertyFilter,
} from '../../../services/instance'
import { formatDate, formatTime, toIsoDate } from '../../../utils/dateValue'

/** A value as shown in a list or the Info tab: list values by name, dates in the locale. */
export const displayValue = (property: SchemaProperty | undefined, value: string | undefined): string => {
	if (value === undefined || value === '') return ''
	if (!property) return value
	if (property.enumValues?.length) return property.enumValues.find(entry => entry.id === value || entry.name === value)?.name ?? value
	switch (property.storageType) {
		case StorageType.Date:
			return formatDate(value)
		case StorageType.Time:
			return formatTime(value)
		case StorageType.Boolean:
			return value === 'true' ? 'Yes' : value === 'false' ? 'No' : value
		default:
			return value
	}
}

/** Whether a value fits the data type and bounds of its property; the reason when it does not. */
export const validate = (property: SchemaProperty, value: string): string | undefined => {
	if (value === '') return undefined
	const number = Number(value.replace(',', '.'))
	switch (property.storageType) {
		case StorageType.Integer:
			if (!/^-?\d+$/.test(value)) return 'Whole number expected'
			break
		case StorageType.Real:
			if (Number.isNaN(number)) return 'Number expected'
			break
		case StorageType.Date:
			if (!toIsoDate(value)) return 'Date expected'
			return undefined
		default:
			return undefined
	}
	if (property.min && number < Number(property.min)) return `At least ${property.min}`
	if (property.max && number > Number(property.max)) return `At most ${property.max}`
	return undefined
}


export const operatorLabels: Record<FilterOperator, string> = {
	[FilterOperator.In]: 'is one of',
	[FilterOperator.NotIn]: 'is none of',
	[FilterOperator.Contains]: 'contains',
	[FilterOperator.AtLeast]: 'at least',
	[FilterOperator.AtMost]: 'at most',
	[FilterOperator.From]: 'from',
	[FilterOperator.Until]: 'until',
	[FilterOperator.Recorded]: 'is recorded',
	[FilterOperator.NotRecorded]: 'is not recorded',
}

/** The conditions that fit a property: by value list, number, date, text or yes/no. */
export const operatorsFor = (property: SchemaProperty): FilterOperator[] => {
	const presence = [FilterOperator.Recorded, FilterOperator.NotRecorded]
	if (property.enumValues?.length || property.storageType === StorageType.Boolean)
		return [FilterOperator.In, FilterOperator.NotIn, ...presence]
	switch (property.storageType) {
		case StorageType.Integer:
		case StorageType.Real:
			return [FilterOperator.AtLeast, FilterOperator.AtMost, FilterOperator.In, ...presence]
		case StorageType.Date:
			return [FilterOperator.From, FilterOperator.Until, ...presence]
		default:
			return [FilterOperator.Contains, FilterOperator.In, ...presence]
	}
}

/** Describes a filter for its chip, e.g. "Covering is one of Carpet, Tiles". */
export const describeFilter = (filter: PropertyFilter, property: SchemaProperty | undefined) => {
	const name = property?.name ?? filter.propertyId
	const operator = operatorLabels[filter.operator ?? FilterOperator.In]
	const values = (filter.values ?? []).map(value => displayValue(property, value)).join(', ')
	return values ? `${name} ${operator} ${values}` : `${name} ${operator}`
}

/** A property of the navigation schema in the shape the instance editors work with. */
export const toMetadataProperty = (property: SchemaProperty, name = property.name): MetadataProperty => ({
	id: property.id,
	name,
	propertySetName: property.propertySetName,
	isReadOnly: !property.isWritable,
	storageType: property.storageType,
	propertyType: property.propertyType || (property.enumValues?.length ? 'PropertyEnum' : 'PropertySimple'),
	enumValues: property.enumValues,
	min: property.min,
	max: property.max,
})

/**
 * The value as the instance editors keep it: list values by name, everything else as text, and
 * an input that is not a number (yet) as empty.
 */
export const fromEditorValue = (value: unknown): string =>
	value === undefined || value === null || (typeof value === 'number' && Number.isNaN(value)) ? '' : String(value)

/** A list value stored by id shows and edits by its name, as in the instance editors. */
export const toEditorValue = (property: SchemaProperty, value: string) => (property.enumValues?.length ? displayValue(property, value) : value)
