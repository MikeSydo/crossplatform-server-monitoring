import { Button } from '@mui/material';
import { Link } from 'react-router';
import { EmptyState } from '../components/states/EmptyState';

export function NotFound() {
  return (
    <EmptyState title="Page not found">
      <Button component={Link} to="/" sx={{ mt: 2 }}>
        Back to hosts
      </Button>
    </EmptyState>
  );
}
