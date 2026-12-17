import { createBrowserRouter } from "react-router";
import { RouteError } from "./components/PageState";
import { OperatorOnly, Shell } from "./components/Shell";
import { ClientPage } from "./routes/ClientPage";
import { ClientsPage } from "./routes/ClientsPage";
import { CouriersPage } from "./routes/CouriersPage";
import { DashboardPage } from "./routes/DashboardPage";
import { DispatchPage } from "./routes/DispatchPage";
import { DispatchesPage } from "./routes/DispatchesPage";
import { EventPage } from "./routes/EventPage";
import { EventsPage } from "./routes/EventsPage";
import { NotFoundPage } from "./routes/NotFoundPage";
import { SettingsPage } from "./routes/SettingsPage";
import { ShreddedPage } from "./routes/ShreddedPage";
import { SystemPage } from "./routes/SystemPage";

export const router = createBrowserRouter([
  {
    path: "/",
    element: <Shell />,
    // A page that throws is caught twice over. The inner boundary keeps the sidebar and shows the
    // error where the page would have been; the outer one catches the shell itself.
    errorElement: <RouteError />,
    children: [
      {
        errorElement: <RouteError />,
        children: [
          { index: true, element: <DashboardPage /> },
          { path: "dispatches", element: <DispatchesPage /> },
          { path: "dispatches/:dispatchId", element: <DispatchPage /> },
          { path: "events", element: <EventsPage /> },
          { path: "events/:eventId", element: <EventPage /> },
          { path: "shredded", element: <ShreddedPage /> },
          { path: "clients", element: <ClientsPage /> },
          { path: "clients/:handle", element: <ClientPage /> },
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
          {
            path: "settings",
            element: (
              <OperatorOnly>
                <SettingsPage />
              </OperatorOnly>
            ),
          },
          { path: "*", element: <NotFoundPage /> },
        ],
      },
    ],
  },
]);
