namespace RegistrationService;

record Registration(
    string RegistrationId,
    string RequestId,
    string StudentId,
    string? RoomId,
    DateTime RegistrationDate,
    DateTime StartDate,
    DateTime EndDate,
    string Status,
    string? Note,
    DateTime? ReservedUntil,
    string? CorrelationId,
    DateTime? CreatedAt = null,
    DateTime? UpdatedAt = null,
    string? ReservationRequestId = null,
    ApplicationDetails? ApplicationDetails = null);

record RegHistory(string HistoryId, string RegistrationId, string? OldStatus, string NewStatus, string ChangedBy, DateTime ChangedAt, string? Reason, string? CorrelationId);
// Submitted form data belongs to this application. Later profile edits must not
// silently change the information the student declared and the administrator reviewed.
record ApplicationDetails(
    string? Email,
    string? Phone,
    string? Address,
    string? EmergencyContactName,
    string? EmergencyContactPhone,
    string? EmergencyRelationship,
    string? Semester,
    string? Reason,
    string? SpecialNeeds,
    bool DeclarationAccepted);
record CreateRegistration(string StudentId, DateTime StartDate, DateTime EndDate, string? Note, ApplicationDetails? ApplicationDetails = null);
record SelectRoomRequest(string RoomId);
record ReviewDecision(string? Reason = null);
record Idempotency(string Key, string RequestHash, string RegistrationId, string ResponseJson, DateTime CreatedAt, string Operation = "create");
record SagaJournal(string OperationId, string RegistrationId, string Action, string State, string ReservationRequestId, string RoomId, string StudentId, string? CorrelationId, DateTime CreatedAt, DateTime UpdatedAt, string? Error = null, string? IdempotencyKey = null, string? RequestHash = null);
