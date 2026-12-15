// Copyright (c) 2025 Ekkodale GmbH. All rights reserved.
//
// This file is part of the gaeco platform system.
//
// Use of this file is governed by the terms of the license
// in LICENSE.md at the root of this repository.
// Unauthorized copying, modification, distribution, or use of this file,
// via any medium, is strictly prohibited except as expressly permitted
// under that license.

import { useState, useEffect, useMemo, useDeferredValue } from 'react';
import {
  Typography,
  Box,
  TextField,
  Accordion,
  AccordionSummary,
  AccordionDetails,
  Chip,
  IconButton,
  InputAdornment,
  LinearProgress,
  Skeleton,
  ToggleButton,
  ToggleButtonGroup,
  Tooltip,
} from '@mui/material';
import ExpandMoreIcon from '@mui/icons-material/ExpandMore';
import LockOutlinedIcon from '@mui/icons-material/LockOutlined';
import SearchIcon from '@mui/icons-material/Search';
import UnfoldLessIcon from '@mui/icons-material/UnfoldLess';
import UnfoldMoreIcon from '@mui/icons-material/UnfoldMore';
import { PropertyInputField } from './components/PropertyInputField';
import { useGetClassification } from '../../hooks';
import { pendingSx } from '../instances/pendingSx';
import {
  type InstanceService_Api_Dto_MetadataProperty,
  Guideline_Model_Enums_StorageType,
} from '../../services/instance';

interface GuidelinePropertyEditorProps {
  classificationId: string;
  currentValues?: Record<string, unknown>;
  useCaseId: string;
  onPropertiesChange: (properties: Record<string, unknown>) => void;
  metadataProperties?: InstanceService_Api_Dto_MetadataProperty[];
  /** Names of the properties whose value is not saved yet, marked as in the tables. */
  pendingProperties?: ReadonlySet<string>;
  /**
   * Properties whose value differs between the instances edited together, shown as Mixed; true
   * where every one of them has a value, which counts the property as filled.
   */
  mixedProperties?: ReadonlyMap<string, boolean>;
}

const isFilled = (v: unknown) => v !== undefined && v !== '' && v !== null;

/** Which properties are listed: all, the ones the user may change, or the ones without a value. */
type PropertyFilter = 'all' | 'editable' | 'empty';

// Booleans are always in a valid state (true or false) — exclude from fill counter.
const isCounted = (p: InstanceService_Api_Dto_MetadataProperty) =>
  p.storageType !== Guideline_Model_Enums_StorageType.Boolean;

// Text and choices take the whole width; numbers, dates, times, characters and booleans go two to a row.
const isFullWidth = (p: InstanceService_Api_Dto_MetadataProperty) =>
  p.propertyType === 'PropertyEnum' ||
  p.propertyType === 'PropertySuperEnum' ||
  p.propertyType === 'PropertyTree' ||
  p.storageType === Guideline_Model_Enums_StorageType.String;

export default function GuidelinePropertyEditor({
  classificationId,
  useCaseId,
  currentValues,
  onPropertiesChange,
  metadataProperties,
  pendingProperties,
  mixedProperties,
}: Readonly<GuidelinePropertyEditorProps>) {
  const [newProperties, setNewProperties] = useState<Record<string, unknown>>(currentValues ?? {});
  // Takes over new values handed in from outside while rendering, instead of in an effect
  // that would render once more with the stale values first.
  const [prevCurrentValues, setPrevCurrentValues] = useState(currentValues);
  if (currentValues !== prevCurrentValues) {
    setPrevCurrentValues(currentValues);
    if (currentValues) setNewProperties(currentValues);
  }
  const [searchInput, setSearchInput] = useState('');
  const [search, setSearch] = useState('');
  const [filter, setFilter] = useState<PropertyFilter>('all');
  // Taken when Empty is chosen, so that a property stays while its value is typed in.
  const [emptyWhenChosen, setEmptyWhenChosen] = useState<ReadonlySet<string>>(new Set());
  const [expandedSets, setExpandedSets] = useState<ReadonlySet<string>>(new Set());

  // Debounce search by 250ms
  useEffect(() => {
    const t = setTimeout(() => setSearch(searchInput), 250);
    return () => clearTimeout(t);
  }, [searchInput]);

  const {
    data: classification,
    isLoading,
    error,
  } = useGetClassification(
    metadataProperties ? undefined : useCaseId,
    metadataProperties ? undefined : classificationId,
  );

  const handlePropertyChange = (propertyName: string, value: unknown) => {
    const updatedProperties = { ...newProperties, [propertyName]: value };
    setNewProperties(updatedProperties);
    onPropertiesChange(updatedProperties);
  };

  // Build the flat property list once when classification data arrives.
  // useMemo stabilises the reference so useDeferredValue can detect "new data".
  const allProperties = useMemo<InstanceService_Api_Dto_MetadataProperty[]>(() => {
    if (metadataProperties) return metadataProperties;
    const props: InstanceService_Api_Dto_MetadataProperty[] = [];
    classification?.propertySets?.forEach((propertySet) => {
      propertySet.properties?.forEach((property) => {
        if (property.right === 'None') return;
        props.push({
          id: property.id,
          name: property.name,
          storageType: property.storageType as unknown as Guideline_Model_Enums_StorageType,
          propertySetName: propertySet.name ?? undefined,
          isReadOnly: property.right !== 'Write',
          propertyType: property.propertyType ?? 'PropertySimple',
          enumValues: property.enumValues ?? [],
        });
      });
    });
    return props;
  }, [classification, metadataProperties]);

  // Defer rendering the accordion list so the UI stays responsive while React
  // works through the (potentially large) set of PropertyInputField components.
  const deferredProperties = useDeferredValue(allProperties);
  const isTransitioning = deferredProperties !== allProperties;

  const matchesSearch = (p: InstanceService_Api_Dto_MetadataProperty) =>
    !search || p.name?.toLowerCase().includes(search.toLowerCase());

  const hasValue = (p: InstanceService_Api_Dto_MetadataProperty) =>
    isFilled(newProperties[p.name!]) || (mixedProperties?.get(p.name!) === true && !pendingProperties?.has(p.name!));

  const matchesFilter = (p: InstanceService_Api_Dto_MetadataProperty) =>
    filter === 'all' || (filter === 'editable' ? !p.isReadOnly : emptyWhenChosen.has(p.name!));

  const toggleSet = (setName: string) =>
    setExpandedSets(current => {
      const next = new Set(current);
      if (next.has(setName)) next.delete(setName);
      else next.add(setName);
      return next;
    });

  const renderAccordions = (properties: InstanceService_Api_Dto_MetadataProperty[]) => {
    const filtered = properties.filter(p => matchesSearch(p) && matchesFilter(p));

    const grouped = filtered.reduce<Record<string, InstanceService_Api_Dto_MetadataProperty[]>>(
      (acc, prop) => {
        const key = prop.propertySetName ?? '';
        if (!acc[key]) acc[key] = [];
        acc[key].push(prop);
        return acc;
      },
      {}
    );

    if (filtered.length === 0) {
      const reason = search
        ? `No properties match "${search}"`
        : filter === 'editable'
          ? 'You may not change any of these properties'
          : filter === 'empty'
            ? 'Every property has a value'
            : 'This class has no properties';
      return (
        <Typography variant="body2" color="text.secondary" sx={{ p: 2, textAlign: 'center' }}>
          {reason}
        </Typography>
      );
    }

    return Object.entries(grouped).sort(([a], [b]) => a.localeCompare(b)).map(([setName, props]) => {
      const countable = props.filter(isCounted);
      const filledCount = countable.filter(hasValue).length;
      const complete = countable.length > 0 && filledCount === countable.length;
      // Sets are collapsed, so the mark of a pending property has to reach the header.
      const hasPending = props.some(p => pendingProperties?.has(p.name!));
      const locked = props.every(p => p.isReadOnly);

      return (
        <Accordion
          key={setName}
          // A search opens what it found; only the fields of an open set are built.
          expanded={!!search || expandedSets.has(setName)}
          onChange={() => toggleSet(setName)}
          disableGutters
          elevation={0}
          slotProps={{ transition: { unmountOnExit: true } }}
          sx={{ '&:before': { display: 'none' }, border: '1px solid', borderColor: 'divider', mb: 0.5, borderRadius: '4px !important' }}
        >
          <AccordionSummary
            expandIcon={<ExpandMoreIcon />}
            sx={{
              minHeight: 36,
              px: 1.5,
              '& .MuiAccordionSummary-content': { my: 0.5, alignItems: 'center', gap: 1 },
              ...(hasPending && pendingSx),
            }}
          >
            <Typography variant="caption" color="text.primary" noWrap sx={{ flexGrow: 1, fontWeight: 600 }}>
              {setName || 'General'}
            </Typography>
            {locked && (
              <Tooltip title="Read only">
                <LockOutlinedIcon sx={{ fontSize: 14, color: 'text.secondary' }} />
              </Tooltip>
            )}
            <Chip
              label={`${filledCount} / ${countable.length}`}
              size="small"
              color={complete ? 'success' : 'default'}
              sx={{ fontSize: '0.65rem', height: 18, '& .MuiChip-label': { px: 0.75 } }}
            />
          </AccordionSummary>
          <AccordionDetails sx={{ pt: 0.5, pb: 1, px: 1.5 }}>
            {/* Dense: a short field after a long one fills the gap beside the short field before it. */}
            <Box sx={{ display: 'grid', gridTemplateColumns: 'minmax(0, 1fr) minmax(0, 1fr)', gridAutoFlow: 'row dense', gap: 0.5 }}>
              {[...props].sort((a, b) => (a.name ?? '').localeCompare(b.name ?? '')).map((property) => (
                <Box
                  key={property.name}
                  sx={{
                    gridColumn: isFullWidth(property) ? 'span 2' : 'span 1',
                    p: 0.5,
                    ...(pendingProperties?.has(property.name!) && pendingSx),
                  }}
                >
                  <PropertyInputField
                    property={property}
                    value={newProperties[property.name!]}
                    onChange={handlePropertyChange}
                    mixed={mixedProperties?.has(property.name!) && !pendingProperties?.has(property.name!)}
                  />
                </Box>
              ))}
            </Box>
          </AccordionDetails>
        </Accordion>
      );
    });
  };

  const renderToolbar = (properties: InstanceService_Api_Dto_MetadataProperty[]) => {
    const counted = properties.filter(isCounted);
    const filled = counted.filter(hasValue).length;
    const editable = properties.filter(p => !p.isReadOnly).length;
    const setNames = [...new Set(properties.map(p => p.propertySetName ?? ''))];
    const allExpanded = setNames.length > 0 && setNames.every(name => expandedSets.has(name));
    const complete = counted.length > 0 && filled === counted.length;

    return (
      <Box className="shrink-0 pb-2" sx={{ display: 'flex', flexDirection: 'column', gap: 1 }}>
        <Box sx={{ display: 'flex', alignItems: 'center', gap: 0.5 }}>
          <TextField
            size="small"
            placeholder="Search properties…"
            value={searchInput}
            onChange={(e) => setSearchInput(e.target.value)}
            sx={{ flexGrow: 1 }}
            slotProps={{
              input: {
                startAdornment: (
                  <InputAdornment position="start">
                    <SearchIcon fontSize="small" color="action" />
                  </InputAdornment>
                ),
              },
            }}
          />
          <Tooltip title={allExpanded ? 'Collapse all sets' : 'Expand all sets'}>
            <IconButton
              size="small"
              aria-label={allExpanded ? 'Collapse all sets' : 'Expand all sets'}
              onClick={() => setExpandedSets(allExpanded ? new Set() : new Set(setNames))}
            >
              {allExpanded ? <UnfoldLessIcon fontSize="small" /> : <UnfoldMoreIcon fontSize="small" />}
            </IconButton>
          </Tooltip>
        </Box>
        <Box sx={{ display: 'flex', alignItems: 'center', gap: 1 }}>
          <ToggleButtonGroup
            size="small"
            exclusive
            value={filter}
            aria-label="Which properties to list"
            onChange={(_, next: PropertyFilter | null) => {
              if (!next) return;
              if (next === 'empty') {
                setEmptyWhenChosen(new Set(counted.filter(p => !hasValue(p)).map(p => p.name!)));
              }
              setFilter(next);
            }}
            sx={{ '& .MuiToggleButton-root': { py: 0.25, px: 1, textTransform: 'none', fontSize: '0.75rem' } }}
          >
            <ToggleButton value="all">All {properties.length}</ToggleButton>
            <ToggleButton value="editable">Editable {editable}</ToggleButton>
            <ToggleButton value="empty">Empty {counted.length - filled}</ToggleButton>
          </ToggleButtonGroup>
          <Typography
            variant="caption"
            color={complete ? 'success.main' : 'text.secondary'}
            sx={{ ml: 'auto', whiteSpace: 'nowrap' }}
          >
            {filled} / {counted.length} filled
          </Typography>
        </Box>
        <LinearProgress
          variant="determinate"
          value={counted.length ? (filled / counted.length) * 100 : 0}
          color={complete ? 'success' : 'primary'}
          aria-label="Share of properties filled"
          sx={{ height: 4, borderRadius: 2 }}
        />
      </Box>
    );
  };

  if (isLoading || isTransitioning) return (
    <Box sx={{ px: 1, pt: 1 }}>
      <LinearProgress sx={{ mb: 1.5, borderRadius: 1 }} />
      {[...Array(6)].map((_, i) => (
        <Skeleton key={i} variant="rounded" height={36} sx={{ mb: 0.5 }} />
      ))}
    </Box>
  );
  if (error) return <Typography>Error loading classification data.</Typography>;

  return (
    <Box className="flex flex-col min-h-0 flex-1">
      {renderToolbar(deferredProperties)}
      <Box className="flex-1 min-h-0 overflow-y-auto" sx={{ pb: 4 }}>
        {renderAccordions(deferredProperties)}
      </Box>
    </Box>
  );
}
