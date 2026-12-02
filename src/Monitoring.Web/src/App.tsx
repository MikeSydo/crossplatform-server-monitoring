import { Route, Routes } from 'react-router';
import { AppShell } from './components/AppShell';
import { ArchivedHosts } from './pages/ArchivedHosts';
import { HostDetail } from './pages/HostDetail';
import { HostList } from './pages/HostList';
import { NotFound } from './pages/NotFound';

export function App() {
  return (
    <Routes>
      <Route element={<AppShell />}>
        <Route index element={<HostList />} />
        <Route path="archived" element={<ArchivedHosts />} />
        <Route path="hosts/:id" element={<HostDetail />} />
        <Route path="*" element={<NotFound />} />
      </Route>
    </Routes>
  );
}
