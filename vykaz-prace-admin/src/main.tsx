import { createRoot } from 'react-dom/client';
import { App } from '../../vykaz-prace-client/src/App';
import '../../vykaz-prace-client/src/style.css';

createRoot(document.getElementById('root')!).render(<App administration />);
