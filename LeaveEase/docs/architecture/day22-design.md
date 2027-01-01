# LeaveEase — Day 22 Architecture Design

## 1. Product Overview

LeaveEase is a Leave Management System that allows employees to submit leave requests, view their leave history and request status, and allows authorized managers to approve or reject requests.

The initial product scope includes employee details, leave requests, approval workflows, leave history, and notifications.

## 2. Architecture

LeaveEase follows Clean Architecture within a Modular Monolith.

- **LeaveEase.Api:** Exposes HTTP endpoints and handles application entry.
- **LeaveEase.Application:** Contains use cases, application workflows, and interfaces.
- **LeaveEase.Domain:** Contains core business entities, aggregates, and business rules.
- **LeaveEase.Infrastructure:** Implements persistence, messaging, and external integrations.

The application is initially one deployable system. Business modules remain logically separated without introducing independent microservices.

## 3. Bounded Contexts

1. **Employee Management:** Maintains employee information and manager relationships.
2. **Leave Management:** Handles leave types, leave requests, leave balances, and request history.
3. **Approval Management:** Handles manager decisions on pending leave requests.
4. **Notification Management:** Handles notifications for submitted, approved, and rejected requests.

These are logical modules within the same application.

## 4. Core Aggregate — LeaveRequest

LeaveRequest is the central domain aggregate.

Key properties:
- LeaveRequestId
- EmployeeId
- LeaveType
- StartDate
- EndDate
- Reason
- Status
- SubmittedAt
- ReviewedBy
- ReviewedAt

Possible statuses: Pending, Approved, Rejected, and Cancelled.

Business invariants:
- StartDate must not be later than EndDate.
- An employee must not have overlapping active leave requests.
- Every new request starts with Pending status.
- Only pending requests can be approved or rejected.
- Only an authorized manager can make an approval decision.

## 5. Asynchronous Workflows

When an employee submits a leave request:

1. The API validates the request.
2. The request is saved in the database.
3. A LeaveRequested event is recorded using the Outbox pattern.
4. A background worker publishes the event to Azure Service Bus.
5. A notification handler processes the event and notifies the relevant users.

Approval and rejection will follow a similar event-driven notification flow.

The Outbox pattern will help ensure that business changes and their corresponding events are recorded reliably.

## 6. Future Implementation Direction

Future stages will introduce SQL Server persistence, Azure Service Bus, a background worker, managed identity, Azure infrastructure as code, monitoring, and security controls.

These integrations are intentionally documented rather than implemented in this initial scaffold.
