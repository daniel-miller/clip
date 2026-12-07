import { createBrowserRouter } from "react-router";
import { OperatorOnly, Shell } from "./components/Shell";
import { ClientPage } from "./routes/ClientPage";
import { ClientsPage } from "./routes/ClientsPage";
import { CouriersPage } from "./routes/CouriersPage";
import { DispatchPage } from "./routes/DispatchPage";
import { DispatchesPage } from "./routes/DispatchesPage";
import { NotFoundPage } from "./routes/NotFoundPage";
import { ShreddedPage } from "./routes/ShreddedPage";
import { SystemPage } from "./routes/SystemPage";

export const router = createBrowserRouter([
  {
    path: "/",
    element: <Shell />,
    children: [
      { index: true, element: <DispatchesPage /> },
      { path: "dispatches/:dispatchId", element: <DispatchPage /> },
      {
        path: "shredded",
        element: (
          <OperatorOnly>
            <ShreddedPage />
          </OperatorOnly>
        ),
      },
      { path: "clients", element: <ClientsPage /> },
      {
        path: "clients/:handle",
        element: (
          <OperatorOnly>
            <ClientPage />
          </OperatorOnly>
        ),
      },
      {
        path: "couriers",
        element: (
          <OperatorOnly>
            <CouriersPage />
          </OperatorOnly>
        ),
      },
      {
        path: "about",
        element: (
          <OperatorOnly>
            <SystemPage />
          </OperatorOnly>
        ),
      },
      { path: "*", element: <NotFoundPage /> },
    ],
  },
]);
