using litra.Core;
using litra.Validation;

namespace litra;

public class FuelTank
{
    public string Name { get; private set; } = string.Empty;
    public int Id { get; private set; }
    public string Location { get; private set; } = string.Empty;
    public FuelType Fuel { get; private set; }
    public decimal Capacity { get; private set; }
    public decimal InitialLevel { get; private set; }
    public bool IsActive { get; private set; } = true;
    
    public FuelTank(string name, string location, decimal capacity,  decimal initialLevel) 
    {   
        
        Name = ValidateData.ValidateRequiredText(
            value: name,
            paramName: nameof(name),
            message: "Il nome non può essere vuoto"
            );
        
        Location = ValidateData.ValidateRequiredText(
            value: location,
            paramName: nameof(location),
            message: "La località non può essere vuota"
            );
        ChangeCapacity(capacity);
        CheckInitialLevel(initialLevel);
        InitialLevel = initialLevel;
        Fuel = FuelType.Diesel;
    }

    public void ChangeCapacity(decimal capacity)
    {
        Capacity = ValidateData.ValidatePositiveNumber(
            value: capacity,
            paramName: nameof(capacity),
            message: "La capacità deve essere maggiore di 0");
    }

    private void CheckInitialLevel(decimal initialLevel)
    {
        if (initialLevel < 0 || initialLevel > Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(initialLevel),
                "La giacenza iniziale non può essere negativa o maggiore della capacità del serbatoio");
        }
    }

    public void Activate()
    {
        if (IsActive)
        {
            throw new InvalidOperationException(
                "Il serbatoio è già attivo"
            );
        }
        IsActive = true;
    }

    public void Deactivate()
    {
        if (!IsActive)
        {
            throw new InvalidOperationException(
                "Il serbatoio è già disattivo."
            );
        }
        IsActive = false;
    }
    
}