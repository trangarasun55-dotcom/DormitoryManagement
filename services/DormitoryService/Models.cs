namespace DormitoryService;
record Room(string RoomId,string RoomCode,string BuildingId,string BuildingName,int FloorNumber,string RoomType,int Capacity,int ReservedSlots,int OccupiedSlots,decimal Price,string Status="ACTIVE",DateTime? CreatedAt=null,DateTime? UpdatedAt=null,string? ImageUrl=null,string? Description=null,decimal? AreaSqm=null,string[]? Amenities=null){ public int AvailableSlots=>Math.Max(0,Capacity-ReservedSlots-OccupiedSlots); }
record Reservation(string ReservationId,string RequestId,string RoomId,string StudentId,string Status,DateTime CreatedAt,DateTime? ExpiresAt,string? ReleaseReason=null,string? CorrelationId=null);
record HoldRequest(string StudentId,string RequestId,DateTime? ExpiresAt,string? RegistrationId=null);
record Building(string BuildingId,string BuildingName,string? Address,string Status="ACTIVE",string? ImageUrl=null,string? Description=null,int? FloorCount=null);
record RoomWrite(string RoomCode,string? BuildingId,string? BuildingName,int FloorNumber,string RoomType,int Capacity,decimal Price,string? Status="ACTIVE",string? ImageUrl=null,string? Description=null,decimal? AreaSqm=null,string[]? Amenities=null);
