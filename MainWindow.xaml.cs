using System.Collections.ObjectModel;
using System.IO;
using Microsoft.Data.Sqlite;
using System.Windows;
using System.Windows.Controls;

namespace MyProjec_two;

public partial class MainWindow : Window
{
    private readonly string _connectionString;
    private readonly ObservableCollection<TaskItem> _tasks = [];
    private readonly ObservableCollection<UserItem> _users = [];

    public MainWindow()
    {
        InitializeComponent();
        var dbPath = Path.Combine(AppContext.BaseDirectory, "top_workspace.db");
        _connectionString = new SqliteConnectionStringBuilder { DataSource = dbPath, ForeignKeys = true }.ToString();
        TasksList.ItemsSource = _tasks;
        UsersCombo.ItemsSource = _users;
        try { LoadData(); }
        catch (Exception ex) { MessageBox.Show($"Не удалось открыть базу данных:\n{ex.Message}", "Ошибка", MessageBoxButton.OK, MessageBoxImage.Error); }
    }

    private void LoadData()
    {
        using var connection = OpenConnection();
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, title, COALESCE(primary_assignee_id, 0) FROM tasks ORDER BY id";
            using var reader = command.ExecuteReader();
            while (reader.Read()) _tasks.Add(new TaskItem(reader.GetInt64(0), reader.GetString(1), reader.GetInt64(2)));
        }
        using (var command = connection.CreateCommand())
        {
            command.CommandText = "SELECT id, full_name FROM users WHERE status = 'active' ORDER BY full_name";
            using var reader = command.ExecuteReader();
            while (reader.Read()) _users.Add(new UserItem(reader.GetInt64(0), reader.GetString(1)));
        }
        if (_tasks.Count == 0) CurrentAssigneeText.Text = "В базе пока нет задач.";
    }

    private SqliteConnection OpenConnection()
    {
        var connection = new SqliteConnection(_connectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA foreign_keys = ON;";
        command.ExecuteNonQuery();
        return connection;
    }

    private void TasksList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (TasksList.SelectedItem is not TaskItem task) return;
        SelectedTaskText.Text = $"#{task.Id} · {task.Title}";
        var current = _users.FirstOrDefault(u => u.Id == task.AssigneeId);
        UsersCombo.SelectedItem = current;
        CurrentAssigneeText.Text = current is null ? "Исполнитель пока не назначен." : $"Назначен: {current.FullName}";
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (TasksList.SelectedItem is not TaskItem task)
        {
            MessageBox.Show("Сначала выберите задачу.", "Назначение исполнителя", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        if (UsersCombo.SelectedItem is not UserItem user)
        {
            MessageBox.Show("Выберите активного пользователя.", "Назначение исполнителя", MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }

        try
        {
            using var connection = OpenConnection();
            using var transaction = connection.BeginTransaction();
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "DELETE FROM task_participants WHERE task_id = $taskId AND participant_role = 'primary'";
                command.Parameters.AddWithValue("$taskId", task.Id);
                command.ExecuteNonQuery();
            }
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "INSERT INTO task_participants(task_id, user_id, participant_role, contribution_pct) VALUES($taskId, $userId, 'primary', NULL)";
                command.Parameters.AddWithValue("$taskId", task.Id);
                command.Parameters.AddWithValue("$userId", user.Id);
                command.ExecuteNonQuery();
            }
            using (var command = connection.CreateCommand())
            {
                command.Transaction = transaction;
                command.CommandText = "UPDATE tasks SET primary_assignee_id = $userId, updated_at = datetime('now') WHERE id = $taskId";
                command.Parameters.AddWithValue("$taskId", task.Id);
                command.Parameters.AddWithValue("$userId", user.Id);
                command.ExecuteNonQuery();
            }
            transaction.Commit();
            task.AssigneeId = user.Id;
            CurrentAssigneeText.Text = $"Назначен: {user.FullName}";
            MessageBox.Show("Основной исполнитель сохранён.", "Готово", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        catch (SqliteException ex)
        {
            MessageBox.Show($"База данных отклонила назначение:\n{ex.Message}", "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
        }
        catch (Exception ex)
        {
            MessageBox.Show($"Не удалось сохранить назначение:\n{ex.Message}", "Ошибка сохранения", MessageBoxButton.OK, MessageBoxImage.Error);
        }
    }

    private sealed class TaskItem(long id, string title, long assigneeId)
    {
        public long Id { get; } = id;
        public string Title { get; } = title;
        public long AssigneeId { get; set; } = assigneeId;
        public string Display => $"#{Id}  {Title}";
    }

    private sealed record UserItem(long Id, string FullName);
}
