import { listHosts } from '../api/hosts';
import { usePolling } from './usePolling';

const load = (signal: AbortSignal) => listHosts(signal);

export const useHosts = () => usePolling(load);
