# Notification Service

Sends a confirmation to the customer when a booking is confirmed. It only reacts to events and has
no REST endpoints of its own and no database.

## Responsibilities

- Listen for `booking.confirmed` from Booking Service
- Send the confirmation on every channel: email and SMS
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

Each channel is an `INotificationSender` (`EmailNotificationSender`, `SmsNotificationSender`).
A channel that fails is tried up to 3 times with 2 seconds between attempts. If one channel keeps
failing, the other channels are still sent, and the message is still acknowledged, so it is not
handled again and again.

## Receipt by email

When a booking is confirmed, the customer gets a receipt by email with booking number, car, pick-up
and drop-off date and the total price (`ReceiptBuilder`).

`BookingConfirmedEvent` does not contain the customer's email address, so the service looks it up in
User Service (`GET /api/v1/users/{id}`) and the car's name in Car Service (`GET /api/v1/cars/{id}`)
(`BookingInfoClient`). User Service only lets staff read another customer's profile, so the service
creates its own short-lived token (2 minutes, role `Employee`) signed with the shared JWT key. If a
lookup fails, the receipt is sent without that detail; without an email address nothing is sent, but
the message is still acknowledged.

`EmailNotificationSender` sends the email over SMTP (MailKit):

- **Docker Compose:** every mail is caught by **Mailpit**. Open the inbox at http://localhost:8025.
- **Real provider:** set `SMTP_HOST`, `SMTP_PORT`, `SMTP_USERNAME`, `SMTP_PASSWORD` and `SMTP_FROM`
  in `.env` (or a Kubernetes Secret). No code change is needed.
- **No `Smtp:Host`** (e.g. run alone from Rider): the email is only written to the log.

`SmsNotificationSender` still only writes to the log, because the system has no phone numbers and
no SMS provider.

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
