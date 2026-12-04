import { getTranslation } from '../../../lib/i18n';
import { formatLatinNumber } from '../../../lib/formatters';
import { createClientUuid, FloorElementType, FloorPlanElement } from './floorPlanTypes';

export type FloorPlanPresetId = 'mobile_shop' | 'supermarket' | 'warehouse_corridors';

function makePresetElement(
  elementType: FloorElementType,
  code: string | null,
  label: string,
  zoneName: string | null,
  posX: number,
  posY: number,
  widthCells: number,
  heightCells: number,
  levelsCount = 4
): FloorPlanElement {
  return {
    id: createClientUuid(),
    elementType,
    code,
    label,
    zoneName,
    posX,
    posY,
    widthCells,
    heightCells,
    rotation: 0,
    levelsCount: elementType === 'RACK' || elementType === 'SHOWCASE' ? levelsCount : 1,
    totalItems: 0,
    totalPieces: 0,
    occupancyPercent: 0,
    hasLowStock: false,
    items: []
  };
}

export function buildFloorPlanPreset(
  presetId: FloorPlanPresetId,
  lang: 'ar' | 'en'
): {
  gridCols: number;
  gridRows: number;
  cellSizeMeters: number;
  lengthMeters: number;
  widthMeters: number;
  elements: FloorPlanElement[];
} {
  const tr = (key: string) => getTranslation(lang, `ui.warehouseFloorPlan.${key}`);
  const showroomZone = getTranslation(lang, 'ui.warehouseRacks.zonePresetShowroom');
  const mainZone = getTranslation(lang, 'ui.warehouseRacks.zonePresetMain');
  const workshopZone = getTranslation(lang, 'ui.warehouseRacks.zonePresetWorkshop');

  if (presetId === 'mobile_shop') {
    return {
      gridCols: 24,
      gridRows: 16,
      cellSizeMeters: 0.5,
      lengthMeters: 12,
      widthMeters: 8,
      elements: [
        makePresetElement('DOOR', 'D-01', tr('presetLabelEntrance'), showroomZone, 10, 15, 4, 1, 1),
        makePresetElement('SHOWCASE', 'S-01', tr('presetLabelShowcaseFront'), showroomZone, 2, 12, 6, 2, 1),
        makePresetElement('SHOWCASE', 'S-02', tr('presetLabelShowcaseSide'), showroomZone, 2, 6, 2, 6, 1),
        makePresetElement('WORKBENCH', 'W-01', tr('presetLabelWorkbench'), workshopZone, 16, 10, 6, 3, 1),
        makePresetElement('WALL', null, tr('presetLabelPartition'), workshopZone, 15, 7, 7, 1, 1),
        makePresetElement('AISLE_LABEL', null, `${tr('presetLabelAisle')} ${formatLatinNumber(1)}`, showroomZone, 9, 8, 5, 2, 1),
        makePresetElement('RACK', 'A-01', `${tr('presetLabelBackRack')} ${formatLatinNumber(1)}`, mainZone, 2, 1, 6, 2, 4),
        makePresetElement('RACK', 'A-02', `${tr('presetLabelBackRack')} ${formatLatinNumber(2)}`, mainZone, 9, 1, 6, 2, 4),
        makePresetElement('RACK', 'A-03', `${tr('presetLabelBackRack')} ${formatLatinNumber(3)}`, mainZone, 16, 1, 6, 2, 4)
      ]
    };
  }

  if (presetId === 'supermarket') {
    return {
      gridCols: 24,
      gridRows: 16,
      cellSizeMeters: 0.5,
      lengthMeters: 12,
      widthMeters: 8,
      elements: [
        makePresetElement('DOOR', 'D-01', tr('presetLabelEntrance'), showroomZone, 10, 15, 4, 1, 1),
        makePresetElement('WORKBENCH', 'W-01', tr('presetLabelCashierCounter'), showroomZone, 2, 12, 6, 2, 1),
        makePresetElement('SHOWCASE', 'S-01', tr('presetLabelShowcaseFront'), showroomZone, 16, 12, 6, 2, 1),
        makePresetElement('RACK', 'A-01', `${tr('presetLabelWallRack')} ${formatLatinNumber(1)}`, showroomZone, 2, 5, 3, 5, 4),
        makePresetElement('AISLE_LABEL', null, `${tr('presetLabelAisle')} ${formatLatinNumber(1)}`, showroomZone, 6, 6, 2, 3, 1),
        makePresetElement('RACK', 'A-02', `${tr('presetLabelWallRack')} ${formatLatinNumber(2)}`, showroomZone, 9, 5, 3, 5, 4),
        makePresetElement('RACK', 'A-03', `${tr('presetLabelWallRack')} ${formatLatinNumber(3)}`, showroomZone, 13, 5, 3, 5, 4),
        makePresetElement('AISLE_LABEL', null, `${tr('presetLabelAisle')} ${formatLatinNumber(2)}`, showroomZone, 17, 6, 2, 3, 1),
        makePresetElement('RACK', 'A-04', `${tr('presetLabelWallRack')} ${formatLatinNumber(4)}`, showroomZone, 20, 5, 2, 5, 4),
        makePresetElement('RACK', 'B-01', `${tr('presetLabelBackRack')} ${formatLatinNumber(1)}`, mainZone, 2, 1, 9, 2, 5),
        makePresetElement('RACK', 'B-02', `${tr('presetLabelBackRack')} ${formatLatinNumber(2)}`, mainZone, 13, 1, 9, 2, 5)
      ]
    };
  }

  return {
    gridCols: 24,
    gridRows: 16,
    cellSizeMeters: 0.5,
    lengthMeters: 12,
    widthMeters: 8,
    elements: [
      makePresetElement('DOOR', 'D-01', tr('presetLabelLoadingGate'), mainZone, 9, 15, 6, 1, 1),
      makePresetElement('RACK', 'A-01', `${tr('presetLabelBackRack')} A1`, mainZone, 2, 1, 8, 2, 4),
      makePresetElement('RACK', 'A-02', `${tr('presetLabelBackRack')} A2`, mainZone, 14, 1, 8, 2, 4),
      makePresetElement('AISLE_LABEL', null, `${tr('presetLabelCorridor')} A`, mainZone, 8, 4, 8, 1, 1),
      makePresetElement('RACK', 'B-01', `${tr('presetLabelBackRack')} B1`, mainZone, 2, 6, 8, 2, 4),
      makePresetElement('RACK', 'B-02', `${tr('presetLabelBackRack')} B2`, mainZone, 14, 6, 8, 2, 4),
      makePresetElement('AISLE_LABEL', null, `${tr('presetLabelCorridor')} B`, mainZone, 8, 9, 8, 1, 1),
      makePresetElement('RACK', 'C-01', `${tr('presetLabelBackRack')} C1`, mainZone, 2, 11, 8, 2, 4),
      makePresetElement('WORKBENCH', 'W-01', tr('presetLabelWorkbench'), workshopZone, 15, 11, 7, 2, 1)
    ]
  };
}
