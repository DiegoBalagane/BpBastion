import type { AlertView } from '../../api/queries';
import { pl } from '../../i18n/pl';

export const detectorName = (id: string) => pl.alerts.detectors[id] ?? id;
export const alertTitle = (a: Pick<AlertView, 'type'>) => pl.alerts.types[a.type] ?? a.type;
