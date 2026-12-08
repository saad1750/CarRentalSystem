# Notification Service

Sends a confirmation to the customer when a booking is confirmed. It only reacts to events and has
no REST endpoints of its own and no database.

## Responsibilities

- Listen for `booking.confirmed` from Booking Service
- Send a receipt by e-mail, in Danish, with car, pickup/return time, place and price
- Retry a failed sending without affecting the booking

## Events (RabbitMQ)

| Direction | Routing key | Queue |
|---|---|---|
| Consumes | `booking.confirmed` | `notification-service.booking-confirmed` |

The queue is durable. If Notification Service is down, the messages wait in the queue and are
handled when it starts again, so a booking is never affected by a notification problem.
Messages that cannot be handled go to the dead-letter queue `carrental.dead-letter`.
The message format is described in [`../CarRental.BookingService/asyncapi.yaml`](../CarRental.BookingService/asyncapi.yaml).

## Sending and retries

Each channel is an `INotificationSender`. Today there is one: `EmailNotificationSender`.
A channel that fails is tried up to 3 times with 2 seconds between attempts. If one channel keeps
failing, the other channels are still sent, and the message is still acknowledged, so it is not
handled again and again.

## Receipt by email

When a booking is confirmed, the customer gets a receipt by email in Danish with booking number, car,
pickup time and place, return time and the total price (`ReceiptBuilder`).

Since `CarRental.Shared` 2.1.0, Booking Service puts the customer's name and e-mail and the car in
`BookingConfirmedEvent`, so normally nothing has to be looked up. If they are missing (an older event,
or User Service was down when the booking was confirmed), the service looks them up itself
(`BookingInfoClient`): name and e-mail in User Service (`GET /api/v1/users/{id}/contact`) and the
car's name in Car Service (`GET /api/v1/cars/{id}`). The contact endpoint only accepts the role
`Service`, so the service creates its own short-lived token (2 minutes, role `Service`) signed with the
shared JWT key – least privilege: it can read a customer's name and e-mail, nothing else. If a lookup
fails, the receipt is sent without that detail; without an email address nothing is sent, but the
message is still acknowledged.

`EmailNotificationSender` sends the email over SMTP (MailKit):

- **Docker Compose:** every mail is caught by **Mailpit**. Open the inbox at http://localhost:8025.
- **Real provider:** set `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD` and `SMTP_FROM`
  in `.env` (or a Kubernetes Secret). No code change is needed.
- **No `Smtp:Host`** (e.g. run alone from Rider, or Kubernetes without SMTP settings): the email is
  only written to the log.

There is no SMS channel, because customers have no phone number in the system. One can be added as a
new `INotificationSender` without changing the rest of the service.

## Data

No database, by design. Retry state is only kept in memory while a message is being handled.

## Configuration

| Setting | Environment variable | Description |
|---|---|---|
| `RabbitMQ:Host`, `Port`, `Username`, `Password` | `RabbitMQ__Host` … | RabbitMQ connection |
| `Services:UserService`, `Services:CarService` | `Services__UserService` … | Lookup of customer email and car name |
| `Jwt:Issuer`, `Audience`, `Key` | `Jwt__Key` | Signs the short-lived service token for User Service |
| `Smtp:Host`, `Port`, `Security`, `Username`, `Password`, `From` | `Smtp__Host` … | SMTP server. Empty host = log only |

## Run

With the whole system: `docker compose up -d --build`. The sent notifications can be seen in the log:

```
docker compose logs -f notification-service
```

Alone from Rider: `docker compose up -d rabbitmq`, then run the project.

## Scaling

The service only does work when there are messages in its queue. In Kubernetes it is meant to run as
a KEDA ScaledJob on the queue length (the serverless part of the system), so no pod runs while the
queue is empty.

## Tests

```
dotnet test CarRental.NotificationService.Tests
```

The tests check that a confirmation is sent on every channel, that a failing channel is retried
until it succeeds, that it stops after 3 attempts without throwing, and that one failing channel
does not stop the others.
