using litra.Core;
using litra.Validation;

namespace litra;

public class FuelMovement
{
    public int Id { get; private set; }
    public int FuelTankId { get; private set; }
    public int UserId { get; private set; }
    public OperationType Operation { get; private set; }
    public decimal Liters { get; private set; }
    public DateTimeOffset OccurredAt { get; private set; }

    public FuelMovement(int fuelTankId,
        int userId,
        OperationType operation,
        decimal liters,
        DateTimeOffset occurredAt)
    {
        FuelTankId =  ValidateData.ValidatePositiveNumber(
            value: fuelTankId,
            paramName:nameof(fuelTankId),
            message: "L'identificativo del serbatoio non è valido"
            );


        UserId = ValidateData.ValidatePositiveNumber(
            value: userId,
            paramName: nameof(userId),
            message: "L' identificativo dell'utente non è valido"
        );
        
        Operation = operation;
        Liters = ValidateData.ValidatePositiveNumber(
            value: liters,
            paramName: nameof(liters),
            message: "I litri devono essere maggiori di 0"
        );
        OccurredAt = occurredAt;
    }
}