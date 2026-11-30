import { Route, Routes } from 'react-router-dom';
import { Layout } from './components/Layout';
import DashboardPage from './pages/DashboardPage';
import CasesPage from './pages/CasesPage';
import CaseDetailPage from './pages/CaseDetailPage';
import EvidencePage from './pages/EvidencePage';
import InspectorPage from './pages/InspectorPage';
import LogsPage from './pages/LogsPage';
import TimelinePage from './pages/TimelinePage';
import ChallengesPage from './pages/ChallengesPage';
import ChallengeDetailPage from './pages/ChallengeDetailPage';
import ReportsPage from './pages/ReportsPage';
import SystemPage from './pages/SystemPage';
import { EmptyState } from './components/ui';

export default function App() {
  return (
    <Layout>
      <Routes>
        <Route path="/" element={<DashboardPage />} />
        <Route path="/cases" element={<CasesPage />} />
        <Route path="/cases/:id" element={<CaseDetailPage />} />
        <Route path="/evidence" element={<EvidencePage />} />
        <Route path="/inspector" element={<InspectorPage />} />
        <Route path="/logs" element={<LogsPage />} />
        <Route path="/timeline" element={<TimelinePage />} />
        <Route path="/challenges" element={<ChallengesPage />} />
        <Route path="/challenges/:id" element={<ChallengeDetailPage />} />
        <Route path="/reports" element={<ReportsPage />} />
        <Route path="/system" element={<SystemPage />} />
        <Route path="*" element={<EmptyState title="Sayfa bulunamadı">Sol menüden bir modül seçin.</EmptyState>} />
      </Routes>
    </Layout>
  );
}
