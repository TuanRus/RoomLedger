namespace RoomLedger.Core.Common;

/**
 * Loại sự kiện ghi vào audit_event (UPPER_SNAKE_CASE).
 *
 * @author Tuấn
 * @version 1.1
 */
public static class AuditEventTypes
{
    public const string PropertyCreated = "PROPERTY_CREATED";
    public const string PropertyUpdated = "PROPERTY_UPDATED";
    public const string PaymentInfoUpdated = "PAYMENT_INFO_UPDATED";
    public const string PaymentQrConfirmed = "PAYMENT_QR_CONFIRMED";
    public const string PaymentInfoRemoved = "PAYMENT_INFO_REMOVED";
    public const string PaymentQrRemoved = "PAYMENT_QR_REMOVED";
    public const string RoomCreated = "ROOM_CREATED";
    public const string RoomUpdated = "ROOM_UPDATED";
    public const string TenancyCreated = "TENANCY_CREATED";
    public const string TermsSaved = "TERMS_SAVED";
    public const string InviteCreated = "INVITE_CREATED";
    public const string InviteAccepted = "INVITE_ACCEPTED";
    public const string ContractConfirmed = "CONTRACT_CONFIRMED";
    public const string ContractRejected = "CONTRACT_REJECTED";
    public const string UploadRequested = "UPLOAD_REQUESTED";
    public const string MeterReadingConfirmed = "METER_READING_CONFIRMED";
    public const string InvoicesGenerated = "INVOICES_GENERATED";
    public const string InvoiceSent = "INVOICE_SENT";
    public const string InvoiceDisputed = "INVOICE_DISPUTED";
    public const string DisputeResolved = "DISPUTE_RESOLVED";
    public const string InvoicePaid = "INVOICE_PAID";
    public const string InvoicePaymentProofConfirmed = "INVOICE_PAYMENT_PROOF_CONFIRMED";

    // MD-04, MD-06 (Sang)
    public const string InspectionOpened = "INSPECTION_OPENED";
    public const string PhotoDeleted = "PHOTO_DELETED";
    public const string PhotoDeleteDenied = "PHOTO_DELETE_DENIED";
    public const string PhotoIngestRejected = "PHOTO_INGEST_REJECTED";   // Sang: K2, ảnh tới sau khi khóa
    public const string InspectionConfirmed = "INSPECTION_CONFIRMED";
    public const string InspectionLocked = "INSPECTION_LOCKED";
    public const string FindingCharged = "FINDING_CHARGED";     // Sang: BR-27 RULE 1
    public const string FindingDismissed = "FINDING_DISMISSED"; // Sang: BR-27 RULE 2
    public const string FindingAdded = "FINDING_ADDED";         // Sang: BR-27 RULE 3 (mục tay)
    public const string FindingsSent = "FINDINGS_SENT";         // Sang: BR-27 RULE 4
    public const string FindingAccepted = "FINDING_ACCEPTED";   // Sang: BR-28 RULE 1
    public const string FindingDisputed = "FINDING_DISPUTED";   // Sang: BR-28 RULE 2
    public const string FindingDisputeAnswered = "FINDING_DISPUTE_ANSWERED";   // Sang: BR-28 RULE 3
    public const string FindingResolved = "FINDING_RESOLVED";   // Sang: BR-28 RULE 3
    public const string MoveOutSubmitted = "MOVE_OUT_SUBMITTED";   // Sang: BR-25 RULE 4
    public const string TenancySettled = "TENANCY_SETTLED";      // Sang: BR-29 quyết toán
    public const string SettlementPdfCreated = "SETTLEMENT_PDF_CREATED";   // Sang: BR-29 biên bản thanh lý (render-pdf)
    public const string OpeningReadingsSet = "OPENING_READINGS_SET";   // Sang: BR-18 RULE 5
    public const string OpeningReadingsConfirmed = "OPENING_READINGS_CONFIRMED";   // người thuê chấp nhận chỉ số ban đầu trong hợp đồng
    public const string OpeningReadingsDisputed = "OPENING_READINGS_DISPUTED";     // người thuê khiếu nại một chỉ số ban đầu
    public const string TenancyEndStarted = "TENANCY_END_STARTED";
    public const string TenancyEndCancelled = "TENANCY_END_CANCELLED";
    public const string TenancyEnded = "TENANCY_ENDED";
    public const string EvidenceSealed = "EVIDENCE_SEALED";
    public const string EvidenceHashMismatch = "EVIDENCE_HASH_MISMATCH";
}
