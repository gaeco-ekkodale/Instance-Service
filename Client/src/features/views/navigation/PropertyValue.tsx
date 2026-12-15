// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import type { InstanceService_Api_Dto_SchemaProperty as SchemaProperty } from '../../../services/instance'
import { PropertyInputField } from '../../instanceEditor/components/PropertyInputField'
import { fromEditorValue, toEditorValue, toMetadataProperty } from './propertyFormat'

interface PropertyInputProps {
	property: SchemaProperty
	value: string
	onChange: (value: string) => void
	/** The field's label; the property name by default. */
	label?: string
}

/** The instance editor's field for one property, fed with a property of the navigation schema. */
export function PropertyInput({ property, value, onChange, label }: Readonly<PropertyInputProps>) {
	return (
		<PropertyInputField
			property={toMetadataProperty(property, label ?? property.name)}
			value={toEditorValue(property, value)}
			onChange={(_name, next) => onChange(fromEditorValue(next))}
		/>
	)
}
