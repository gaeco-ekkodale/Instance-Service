// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

/* generated using openapi-typescript-codegen -- do not edit */
/* istanbul ignore file */
/* tslint:disable */
/* eslint-disable */
export { ApiError } from './core/ApiError';
export { CancelablePromise, CancelError } from './core/CancelablePromise';
export { OpenAPI } from './core/OpenAPI';
export type { OpenAPIConfig } from './core/OpenAPI';

export { Guideline_Model_Enums_StorageType } from './models/Guideline_Model_Enums_StorageType';
export type { InstanceService_Api_Dto_Graph } from './models/InstanceService_Api_Dto_Graph';
export type { InstanceService_Api_Dto_GraphOverview } from './models/InstanceService_Api_Dto_GraphOverview';
export type { InstanceService_Api_Dto_GraphOverviewClass } from './models/InstanceService_Api_Dto_GraphOverviewClass';
export type { InstanceService_Api_Dto_GraphOverviewLink } from './models/InstanceService_Api_Dto_GraphOverviewLink';
export type { InstanceService_Api_Dto_Neighbourhood } from './models/InstanceService_Api_Dto_Neighbourhood';
export type { InstanceService_Api_Dto_Instance } from './models/InstanceService_Api_Dto_Instance';
export type { InstanceService_Api_Dto_InstanceRelation } from './models/InstanceService_Api_Dto_InstanceRelation';
export type { InstanceService_Api_Dto_BoardPositions } from './models/InstanceService_Api_Dto_BoardPositions';
export type { InstanceService_Api_Dto_InstanceCard } from './models/InstanceService_Api_Dto_InstanceCard';
export type { InstanceService_Api_Dto_NodePositions } from './models/InstanceService_Api_Dto_NodePositions';
export type { InstanceService_Api_Dto_SavedPositions } from './models/InstanceService_Api_Dto_SavedPositions';
export type { InstanceService_Api_Dto_InstanceCardValue } from './models/InstanceService_Api_Dto_InstanceCardValue';
export type { InstanceService_Api_Dto_Metadata } from './models/InstanceService_Api_Dto_Metadata';
export type { InstanceService_Api_Dto_MetadataProperty } from './models/InstanceService_Api_Dto_MetadataProperty';
export type { InstanceService_Api_Dto_MetadataPropertyEnumValue } from './models/InstanceService_Api_Dto_MetadataPropertyEnumValue';
export type { InstanceService_Api_Dto_Ontology_RelationDTO } from './models/InstanceService_Api_Dto_Ontology_RelationDTO';
export type { InstanceService_Api_Dto_Request_CreateInstance } from './models/InstanceService_Api_Dto_Request_CreateInstance';
export type { InstanceService_Api_Dto_Request_CreateInstance_CreateInstanceWithRelation } from './models/InstanceService_Api_Dto_Request_CreateInstance_CreateInstanceWithRelation';
export type { InstanceService_Api_Dto_CreatedInstance } from './models/InstanceService_Api_Dto_CreatedInstance';
export type { InstanceService_Api_Dto_GraphWriteResponse } from './models/InstanceService_Api_Dto_GraphWriteResponse';
export type { InstanceService_Api_Dto_Request_CreateRelation } from './models/InstanceService_Api_Dto_Request_CreateRelation';
export type { InstanceService_Api_Dto_Request_SavePositions } from './models/InstanceService_Api_Dto_Request_SavePositions';
export type { InstanceService_Api_Dto_Request_InstanceUpdate } from './models/InstanceService_Api_Dto_Request_InstanceUpdate';
export type { InstanceService_Api_Dto_Request_InstanceToDelete } from './models/InstanceService_Api_Dto_Request_InstanceToDelete';
export type { InstanceService_Api_Dto_Request_UpdateInstance } from './models/InstanceService_Api_Dto_Request_UpdateInstance';
export type { InstanceService_Api_Dto_UseCase } from './models/InstanceService_Api_Dto_UseCase';
export type { InstanceService_Domain_Models_Classification } from './models/InstanceService_Domain_Models_Classification';
export type { InstanceService_Domain_Models_ClassificationList } from './models/InstanceService_Domain_Models_ClassificationList';
export type { InstanceService_Domain_Models_ClassificationsListSet } from './models/InstanceService_Domain_Models_ClassificationsListSet';
export { InstanceService_Domain_Models_Enums_Accessibility } from './models/InstanceService_Domain_Models_Enums_Accessibility';
export { InstanceService_Domain_Models_Enums_ClassificationRight } from './models/InstanceService_Domain_Models_Enums_ClassificationRight';
export { InstanceService_Domain_Models_Enums_Direction } from './models/InstanceService_Domain_Models_Enums_Direction';
export { InstanceService_Domain_Models_Enums_Placement } from './models/InstanceService_Domain_Models_Enums_Placement';
export { InstanceService_Domain_Models_Enums_PropertyRight } from './models/InstanceService_Domain_Models_Enums_PropertyRight';
export { InstanceService_Domain_Models_Enums_PropertySetRight } from './models/InstanceService_Domain_Models_Enums_PropertySetRight';
export type { InstanceService_Domain_Models_Property } from './models/InstanceService_Domain_Models_Property';
export type { InstanceService_Domain_Models_PropertyEnumValue } from './models/InstanceService_Domain_Models_PropertyEnumValue';
export type { InstanceService_Domain_Models_PropertySet } from './models/InstanceService_Domain_Models_PropertySet';
export type { Microsoft_AspNetCore_Http_HttpValidationProblemDetails } from './models/Microsoft_AspNetCore_Http_HttpValidationProblemDetails';
export type { Microsoft_AspNetCore_Mvc_ProblemDetails } from './models/Microsoft_AspNetCore_Mvc_ProblemDetails';

export { ClassificationsService } from './services/ClassificationsService';
export { InstancesService } from './services/InstancesService';
export { OntologyService } from './services/OntologyService';
export { RelationsService } from './services/RelationsService';
export { UseCasesService } from './services/UseCasesService';
export type { InstanceService_Api_Dto_BrowseItem } from './models/InstanceService_Api_Dto_BrowseItem';
export type { InstanceService_Api_Dto_BrowseQuery } from './models/InstanceService_Api_Dto_BrowseQuery';
export type { InstanceService_Api_Dto_BrowseRelation } from './models/InstanceService_Api_Dto_BrowseRelation';
export type { InstanceService_Api_Dto_BrowseResult } from './models/InstanceService_Api_Dto_BrowseResult';
export type { InstanceService_Api_Dto_ClassificationCount } from './models/InstanceService_Api_Dto_ClassificationCount';
export type { InstanceService_Api_Dto_ClassificationSchema } from './models/InstanceService_Api_Dto_ClassificationSchema';
export { InstanceService_Api_Dto_RelationChangeKind } from './models/InstanceService_Api_Dto_RelationChangeKind';
export type { InstanceService_Api_Dto_RelationChangesResult } from './models/InstanceService_Api_Dto_RelationChangesResult';
export type { InstanceService_Api_Dto_RelationCountResult } from './models/InstanceService_Api_Dto_RelationCountResult';
export type { InstanceService_Api_Dto_RelationOutcome } from './models/InstanceService_Api_Dto_RelationOutcome';
export { InstanceService_Api_Dto_RelationOutcomeStatus } from './models/InstanceService_Api_Dto_RelationOutcomeStatus';
export { InstanceService_Api_Dto_RelationSkipReason } from './models/InstanceService_Api_Dto_RelationSkipReason';
export type { InstanceService_Api_Dto_Request_LockTargets } from './models/InstanceService_Api_Dto_Request_LockTargets';
export type { InstanceService_Api_Dto_Request_RelationChanges } from './models/InstanceService_Api_Dto_Request_RelationChanges';
export type { InstanceService_Api_Dto_SchemaProperty } from './models/InstanceService_Api_Dto_SchemaProperty';
export type { InstanceService_Api_Services_LockState } from './models/InstanceService_Api_Services_LockState';
export { InstanceService_Domain_Models_Navigation_FilterOperator } from './models/InstanceService_Domain_Models_Navigation_FilterOperator';
export type { InstanceService_Domain_Models_Navigation_PropertyFilter } from './models/InstanceService_Domain_Models_Navigation_PropertyFilter';
export { InstanceService_Domain_Models_Navigation_RelationDirection } from './models/InstanceService_Domain_Models_Navigation_RelationDirection';
export type { InstanceService_Domain_Models_Navigation_SortKey } from './models/InstanceService_Domain_Models_Navigation_SortKey';
export type { InstanceService_Domain_Models_Navigation_ValueCount } from './models/InstanceService_Domain_Models_Navigation_ValueCount';
export { NavigationService } from './services/NavigationService';
